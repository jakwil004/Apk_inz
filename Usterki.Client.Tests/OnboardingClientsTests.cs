using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Usterki.Client;
using Usterki.Client.Residents;
using Usterki.Contracts.Auth;
using Usterki.Contracts.Residents;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class OnboardingClientsTests
{
    [Fact]
    public async Task Register_UsesPublicEndpoint_WithoutRoleOrAutomaticLogin()
    {
        using var rig = new TestRig();
        var request = ValidRegistration();
        request.FirstName = "  Jan  ";
        request.LastName = "  Kowalski  ";
        request.Email = "  resident@example.test  ";
        request.Password = "  TestPassword123!  ";

        var result = await rig.Registration.RegisterAsync(request);

        Assert.Equal(rig.Server.UserId, result.UserId);
        var sent = Assert.Single(rig.Server.Requests);
        Assert.Equal("POST", sent.Method);
        Assert.Equal("https://localhost:7226/api/auth/register", sent.Uri);
        Assert.Null(sent.Authorization);
        Assert.Null(rig.Session.User);
        Assert.Null(rig.Store.Token);

        using var json = JsonDocument.Parse(sent.Body!);
        var body = json.RootElement;
        Assert.Equal("Jan", body.GetProperty("firstName").GetString());
        Assert.Equal("Kowalski", body.GetProperty("lastName").GetString());
        Assert.Equal("resident@example.test", body.GetProperty("email").GetString());
        Assert.Equal("  TestPassword123!  ", body.GetProperty("password").GetString());
        Assert.False(body.TryGetProperty("role", out _));
        Assert.False(body.TryGetProperty("organizationId", out _));
    }

    [Fact]
    public async Task RegisterOwner_UsesExistingCombinedRegistrationEndpoint()
    {
        using var rig = new TestRig();

        var result = await rig.Registration.RegisterOwnerAsync(new RegisterOwnerRequest
        {
            FirstName = "Jan",
            LastName = "Kowalski",
            Email = "owner@example.test",
            Password = "TestPassword123!",
            OrganizationName = "  Moje nieruchomości  "
        });

        Assert.Equal(rig.Server.UserId, result.UserId);
        Assert.Equal(rig.Server.OrganizationId, result.OrganizationId);
        var sent = Assert.Single(rig.Server.Requests);
        Assert.Equal("https://localhost:7226/api/auth/register-owner", sent.Uri);
        Assert.Null(sent.Authorization);

        using var json = JsonDocument.Parse(sent.Body!);
        Assert.Equal("Moje nieruchomości",
            json.RootElement.GetProperty("organizationName").GetString());
        Assert.False(json.RootElement.TryGetProperty("role", out _));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Register_ExposesClientError_WithoutRetry(HttpStatusCode status)
    {
        using var rig = new TestRig();
        rig.Server.RegistrationStatus = status;

        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => rig.Registration.RegisterAsync(ValidRegistration()));

        Assert.Equal(status, exception.StatusCode);
        Assert.Single(rig.Server.Requests);
    }

    [Fact]
    public async Task Register_TransportFailure_HasUncertainOutcome_AndIsNotRetried()
    {
        using var rig = new TestRig();
        rig.Server.FailRegistrationTransport = true;

        await Assert.ThrowsAsync<ApiWriteUncertainException>(
            () => rig.Registration.RegisterAsync(ValidRegistration()));

        Assert.Single(rig.Server.Requests);
    }

    [Fact]
    public async Task Register_MissingUserId_DoesNotReportSuccess()
    {
        using var rig = new TestRig();
        rig.Server.ReturnEmptyUserId = true;

        await Assert.ThrowsAsync<ApiWriteUncertainException>(
            () => rig.Registration.RegisterAsync(ValidRegistration()));

        Assert.Single(rig.Server.Requests);
    }

    [Fact]
    public async Task Register_InvalidInput_DoesNotSendRequest()
    {
        using var rig = new TestRig();
        var request = ValidRegistration();
        request.Password = "short";

        await Assert.ThrowsAsync<ValidationException>(
            () => rig.Registration.RegisterAsync(request));

        Assert.Empty(rig.Server.Requests);
    }

    [Fact]
    public async Task Register_CancelledBeforeSending_DoesNotSendRequest()
    {
        using var rig = new TestRig();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rig.Registration.RegisterAsync(
                ValidRegistration(), cancellation.Token));

        Assert.Empty(rig.Server.Requests);
    }

    [Fact]
    public async Task AcceptInvitation_UsesBearer_AndSendsOnlyToken()
    {
        using var rig = new TestRig();
        await rig.LoginAsync();
        var callsBefore = rig.Server.Requests.Count;
        var token = Convert.ToBase64String(Enumerable.Range(0, 64)
            .Select(value => (byte)value).ToArray());

        var result = await rig.Invitations.AcceptAsync(
            new AcceptResidentInvitationRequest { Token = "  " + token + "  " });

        Assert.Equal(rig.Server.OrganizationId, result.OrganizationId);
        Assert.Equal(rig.Server.UnitId, result.UnitId);
        Assert.Equal(callsBefore + 1, rig.Server.Requests.Count);
        var sent = rig.Server.Requests[^1];
        Assert.Equal("POST", sent.Method);
        Assert.Equal("https://localhost:7226/api/invitations/accept", sent.Uri);
        Assert.Equal("Bearer access-1", sent.Authorization);

        using var json = JsonDocument.Parse(sent.Body!);
        Assert.Equal(token, json.RootElement.GetProperty("token").GetString());
        Assert.Single(json.RootElement.EnumerateObject().ToArray());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task AcceptInvitation_Rejection_DoesNotClearSessionOrRetry(
        HttpStatusCode status)
    {
        using var rig = new TestRig();
        await rig.LoginAsync();
        var userBefore = rig.Session.User;
        var refreshBefore = rig.Store.Token;
        var callsBefore = rig.Server.Requests.Count;
        rig.Server.AcceptStatus = status;

        var exception = await Assert.ThrowsAsync<ApiRequestException>(
            () => rig.Invitations.AcceptAsync(new AcceptResidentInvitationRequest
            {
                Token = new string('A', 88)
            }));

        Assert.Equal(status, exception.StatusCode);
        Assert.Equal(callsBefore + 1, rig.Server.Requests.Count);
        Assert.Same(userBefore, rig.Session.User);
        Assert.Equal(refreshBefore, rig.Store.Token);
    }

    private static RegisterRequest ValidRegistration() => new()
    {
        FirstName = "Jan",
        LastName = "Kowalski",
        Email = "resident@example.test",
        Password = "TestPassword123!"
    };

    private sealed class TestRig : IDisposable
    {
        public FakeServer Server { get; } = new();
        public MemoryTokenStore Store { get; } = new();
        public HttpClient Http { get; }
        public AuthSession Session { get; }
        public RegistrationClient Registration { get; }
        public ResidentInvitationsClient Invitations { get; }

        public TestRig()
        {
            Http = new HttpClient(Server)
            {
                BaseAddress = new Uri("https://localhost:7226/")
            };
            Session = new AuthSession(Http, Store, TimeProvider.System);
            Registration = new RegistrationClient(Http);
            Invitations = new ResidentInvitationsClient(new ApiClient(Http, Session));
        }

        public Task LoginAsync() => Session.LoginAsync(new LoginRequest
        {
            Email = "resident@example.test",
            Password = "TestPassword123!"
        });

        public void Dispose()
        {
            Session.Dispose();
            Http.Dispose();
        }
    }

    private sealed class MemoryTokenStore : IRefreshTokenStore
    {
        public string? Token { get; private set; }
        public Task<string?> ReadAsync() => Task.FromResult(Token);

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

    private sealed record RecordedRequest(
        string Method, string Uri, string? Authorization, string? Body);

    private sealed class FakeServer : HttpMessageHandler
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public Guid OrganizationId { get; } = Guid.NewGuid();
        public Guid UnitId { get; } = Guid.NewGuid();
        public List<RecordedRequest> Requests { get; } = [];
        public HttpStatusCode RegistrationStatus { get; set; } = HttpStatusCode.Created;
        public HttpStatusCode AcceptStatus { get; set; } = HttpStatusCode.OK;
        public bool FailRegistrationTransport { get; set; }
        public bool ReturnEmptyUserId { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add(new RecordedRequest(
                request.Method.Method,
                request.RequestUri!.AbsoluteUri,
                request.Headers.Authorization?.ToString(),
                body));

            var path = request.RequestUri.AbsolutePath;

            if (path is "/api/auth/register" or "/api/auth/register-owner")
            {
                if (FailRegistrationTransport)
                    throw new HttpRequestException("Symulowana utrata połączenia.");

                if (RegistrationStatus != HttpStatusCode.Created)
                    return Json(RegistrationStatus, new { message = "Rejestracja odrzucona." });

                if (path == "/api/auth/register-owner")
                    return Json(HttpStatusCode.Created,
                        new RegisterOwnerResponse(UserId, OrganizationId));

                return Json(HttpStatusCode.Created,
                    new RegisterResponse(ReturnEmptyUserId ? Guid.Empty : UserId));
            }

            if (path == "/api/auth/login")
            {
                var now = DateTime.UtcNow;
                return Json(HttpStatusCode.OK, new AuthResponse(
                    "access-1", now.AddMinutes(15),
                    new string('R', 64), now.AddDays(30)));
            }

            if (path == "/api/auth/me")
            {
                return Json(HttpStatusCode.OK, new CurrentUserResponse(
                    UserId, "resident@example.test", "Jan", "Kowalski",
                    Array.Empty<OrganizationMembershipResponse>()));
            }

            if (path == "/api/invitations/accept")
            {
                if (AcceptStatus != HttpStatusCode.OK)
                    return Json(AcceptStatus, new { message = "Zaproszenie odrzucone." });

                return Json(HttpStatusCode.OK,
                    new AcceptedResidentInvitationResponse(OrganizationId, UnitId));
            }

            return Json(HttpStatusCode.NotFound, new { message = "Nieoczekiwany endpoint." });
        }

        private static HttpResponseMessage Json<T>(HttpStatusCode status, T body)
        {
            return new HttpResponseMessage(status) { Content = JsonContent.Create(body) };
        }
    }
}
