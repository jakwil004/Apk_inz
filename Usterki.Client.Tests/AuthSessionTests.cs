using System.Net;
using System.Net.Http.Json;
using Usterki.Client;
using Usterki.Contracts.Auth;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class AuthSessionTests
{
    [Fact]
    public async Task Login_LoadsProfile_AndStoresRefreshToken()
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        Assert.Equal(rig.Server.User.Id, rig.Session.User!.Id);

        Assert.Equal(
            rig.Server.LastTokens!.RefreshToken,
            rig.Store.Token);

        Assert.NotEqual(
            rig.Server.LastTokens.AccessToken,
            rig.Store.Token);
    }

    [Fact]
    public async Task ParallelRequests_RefreshOnlyOnce()
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        rig.Clock.Advance(TimeSpan.FromMinutes(15));

        await Task.WhenAll(
            Enumerable.Range(0, 10)
                .Select(_ => rig.Api.GetAsync<CurrentUserResponse>(
                    "api/auth/me")));

        Assert.Equal(1, rig.Server.RefreshCalls);

        Assert.Equal(
            rig.Server.LastTokens!.RefreshToken,
            rig.Store.Token);

        Assert.NotNull(rig.Session.User);
    }

    [Fact]
    public async Task FailedRefresh_IsNotAutomaticallyRetried()
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        rig.Clock.Advance(TimeSpan.FromMinutes(15));
        rig.Server.FailRefresh = true;

        await Assert.ThrowsAsync<SessionExpiredException>(
            () => rig.Api.GetAsync<CurrentUserResponse>("api/auth/me"));

        Assert.Null(rig.Store.Token);
        Assert.Null(rig.Session.User);

        await Assert.ThrowsAsync<SessionExpiredException>(
            () => rig.Api.GetAsync<CurrentUserResponse>("api/auth/me"));

        Assert.Equal(1, rig.Server.RefreshCalls);
    }

    [Fact]
    public async Task NewClient_RestoresSessionUsingRefreshToken()
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        var previousRefresh = rig.Store.Token;

        using var restored = new AuthSession(
            rig.Http,
            rig.Store,
            rig.Clock);

        await restored.RestoreAsync();

        Assert.Equal(rig.Server.User.Id, restored.User!.Id);
        Assert.Equal(1, rig.Server.RefreshCalls);
        Assert.NotEqual(previousRefresh, rig.Store.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logout_ClearsLocalSession(bool networkFailure)
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        rig.Server.FailLogout = networkFailure;

        var serverConfirmed = await rig.Session.LogoutAsync();

        Assert.Equal(!networkFailure, serverConfirmed);
        Assert.Null(rig.Session.User);
        Assert.Null(rig.Store.Token);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    public async Task AccessErrors_HandleSessionCorrectly(
        HttpStatusCode status,
        bool shouldClearSession)
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        rig.Server.ProfileStatus = status;

        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => rig.Api.GetAsync<CurrentUserResponse>("api/auth/me"));

        Assert.Equal(status, exception.StatusCode);
        Assert.Equal(shouldClearSession, rig.Session.User is null);
        Assert.Equal(shouldClearSession, rig.Store.Token is null);
    }

    [Fact]
    public async Task Client_RejectsAnotherServer()
    {
        using var rig = new TestRig();

        await rig.LoginAsync();

        var callsBefore = rig.Server.TotalCalls;

        await Assert.ThrowsAsync<ArgumentException>(
            () => rig.Api.GetAsync<CurrentUserResponse>(
                "https://example.org/api/auth/me"));

        Assert.Equal(callsBefore, rig.Server.TotalCalls);
    }

    private sealed class TestRig : IDisposable
    {
        public TestClock Clock { get; } = new();
        public MemoryTokenStore Store { get; } = new();

        public FakeServer Server { get; }
        public HttpClient Http { get; }
        public AuthSession Session { get; }
        public ApiClient Api { get; }

        public TestRig()
        {
            Server = new FakeServer(Clock, Store);

            Http = new HttpClient(Server)
            {
                BaseAddress = new Uri("https://localhost:7226/")
            };

            Session = new AuthSession(Http, Store, Clock);
            Api = new ApiClient(Http, Session);
        }

        public Task LoginAsync()
        {
            return Session.LoginAsync(new LoginRequest
            {
                Email = "resident@example.test",
                Password = "TestPassword123!"
            });
        }

        public void Dispose()
        {
            Session.Dispose();
            Http.Dispose();
        }
    }

    private sealed class MemoryTokenStore : IRefreshTokenStore
    {
        public string? Token { get; private set; }

        public Task<string?> ReadAsync()
        {
            return Task.FromResult(Token);
        }

        public Task WriteAsync(string refreshToken)
        {
            Token = refreshToken;
            return Task.CompletedTask;
        }

        public Task ClearAsync()
        {
            Token = null;
            return Task.CompletedTask;
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan duration)
        {
            _now += duration;
        }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        private readonly TestClock _clock;
        private readonly MemoryTokenStore _store;

        private int _issued;
        private int _refreshCalls;
        private int _totalCalls;

        public int RefreshCalls => _refreshCalls;
        public int TotalCalls => _totalCalls;

        public bool FailRefresh { get; set; }
        public bool FailLogout { get; set; }

        public HttpStatusCode ProfileStatus { get; set; } =
            HttpStatusCode.OK;

        public AuthResponse? LastTokens { get; private set; }

        public CurrentUserResponse User { get; } = new(
            Guid.NewGuid(),
            "resident@example.test",
            "Jan",
            "Kowalski",
            new List<OrganizationMembershipResponse>());

        public FakeServer(
            TestClock clock,
            MemoryTokenStore store)
        {
            _clock = clock;
            _store = store;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _totalCalls);

            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/auth/login":
                    return Json(IssueTokens());

                case "/api/auth/refresh":
                    {
                        Interlocked.Increment(ref _refreshCalls);

                        var body = await request.Content!
                            .ReadFromJsonAsync<RefreshRequest>(
                                cancellationToken: cancellationToken);

                        Assert.Equal(
                            LastTokens!.RefreshToken,
                            body!.RefreshToken);

                        //nie może być tokenu
                        Assert.Null(_store.Token);

                        await Task.Yield();

                        if (FailRefresh)
                        {
                            throw new HttpRequestException(
                                "Simulated lost refresh response.");
                        }

                        return Json(IssueTokens());
                    }

                case "/api/auth/me":
                    Assert.Equal(
                        "Bearer",
                        request.Headers.Authorization?.Scheme);

                    Assert.Equal(
                        LastTokens!.AccessToken,
                        request.Headers.Authorization?.Parameter);

                    if (ProfileStatus != HttpStatusCode.OK)
                    {
                        return new HttpResponseMessage(ProfileStatus)
                        {
                            Content = JsonContent.Create(new
                            {
                                code = "test_access_error",
                                detail = "Odmowa dostępu w teście."
                            })
                        };
                    }

                    return Json(User);

                case "/api/auth/logout":
                    if (FailLogout)
                    {
                        throw new HttpRequestException(
                            "Simulated connection failure.");
                    }

                    return new HttpResponseMessage(
                        HttpStatusCode.NoContent);

                default:
                    throw new InvalidOperationException(
                        "Nieoczekiwany adres w teście.");
            }
        }

        private AuthResponse IssueTokens()
        {
            var number = Interlocked.Increment(ref _issued);
            var now = _clock.GetUtcNow().UtcDateTime;

            LastTokens = new AuthResponse(
                $"access-{number}",
                now.AddMinutes(15),
                $"refresh-{number}".PadRight(64, 'x'),
                now.AddDays(30));

            return LastTokens;
        }

        private static HttpResponseMessage Json<T>(T value)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(value)
            };
        }
    }
}