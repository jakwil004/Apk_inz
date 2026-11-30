using System.Net;
using System.Net.Http.Json;
using Usterki.Client;
using Usterki.Client.Tickets;
using Usterki.Contracts.Auth;
using Usterki.Contracts.Tickets;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class ApiPostTests
{
    [Fact]
    public async Task AddComment_SendsBearerAndTrimmedContent()
    {
        var ticketId = Guid.NewGuid();
        var calls = 0;

        using var rig = await CreateRigAsync(async (request, ct) =>
        {
            calls++;

            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(
                $"/api/tickets/{ticketId:D}/comments",
                request.RequestUri!.AbsolutePath);

            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal(
                "access-token",
                request.Headers.Authorization?.Parameter);

            var body = await request.Content!
                .ReadFromJsonAsync<CreateTicketCommentRequest>(
                    cancellationToken: ct);

            Assert.Equal("Wyciek nadal występuje.", body!.Content);

            return Json(
                HttpStatusCode.Created,
                new TicketCommentResponse(
                    Guid.NewGuid(),
                    ticketId,
                    Guid.NewGuid(),
                    "Jan Kowalski",
                    body.Content,
                    DateTime.UtcNow));
        });

        var tickets = new TicketsClient(rig.Api);

        var result = await tickets.AddCommentAsync(
            ticketId,
            new CreateTicketCommentRequest
            {
                Content = "  Wyciek nadal występuje.  "
            });

        Assert.Equal(ticketId, result.TicketId);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UncertainWrite_IsNotAutomaticallyRetried(
        bool serverError)
    {
        var calls = 0;

        using var rig = await CreateRigAsync((request, ct) =>
        {
            calls++;

            if (serverError)
            {
                return Task.FromResult(Json(
                    HttpStatusCode.InternalServerError,
                    new { message = "Błąd serwera." }));
            }

            throw new HttpRequestException("Przerwane połączenie.");
        });

        await Assert.ThrowsAsync<ApiWriteUncertainException>(() =>
            rig.Api.PostAsync<
                CreateTicketCommentRequest,
                TicketCommentResponse>(
                    $"api/tickets/{Guid.NewGuid():D}/comments",
                    new CreateTicketCommentRequest { Content = "Test" }));

        Assert.Equal(1, calls);
        Assert.NotNull(rig.Session.User);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task AccessFailure_HandlesSessionCorrectly(int status)
    {
        var calls = 0;

        using var rig = await CreateRigAsync((request, ct) =>
        {
            calls++;

            return Task.FromResult(Json(
                (HttpStatusCode)status,
                new { message = "Brak dostępu." }));
        });

        var exception = await Record.ExceptionAsync(() =>
            rig.Api.PostAsync<
                CreateTicketCommentRequest,
                TicketCommentResponse>(
                    $"api/tickets/{Guid.NewGuid():D}/comments",
                    new CreateTicketCommentRequest { Content = "Test" }));

        if (status == 401)
        {
            Assert.IsType<SessionExpiredException>(exception);
            Assert.Null(rig.Session.User);
        }
        else
        {
            var apiException =
                Assert.IsType<ApiRequestException>(exception);

            Assert.Equal(HttpStatusCode.Forbidden, apiException.StatusCode);
            Assert.NotNull(rig.Session.User);
        }

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ForeignOrigin_IsRejectedBeforeSending()
    {
        var calls = 0;

        using var rig = await CreateRigAsync((request, ct) =>
        {
            calls++;

            return Task.FromResult(Json(
                HttpStatusCode.OK,
                new { }));
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            rig.Api.PostAsync<
                CreateTicketCommentRequest,
                TicketCommentResponse>(
                    "https://other.example/api/comments",
                    new CreateTicketCommentRequest { Content = "Test" }));

        Assert.Equal(0, calls);
    }

    private static async Task<Rig> CreateRigAsync(
        Func<HttpRequestMessage, CancellationToken,
            Task<HttpResponseMessage>> action)
    {
        var userId = Guid.NewGuid();

        var handler = new StubHandler((request, ct) =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/auth/login":
                    return Task.FromResult(Json(
                        HttpStatusCode.OK,
                        new AuthResponse(
                            "access-token",
                            DateTime.UtcNow.AddMinutes(15),
                            new string('r', 64),
                            DateTime.UtcNow.AddDays(30))));

                case "/api/auth/me":
                    return Task.FromResult(Json(
                        HttpStatusCode.OK,
                        new CurrentUserResponse(
                            userId,
                            "test@example.com",
                            "Jan",
                            "Kowalski",
                            Array.Empty<OrganizationMembershipResponse>())));

                default:
                    return action(request, ct);
            }
        });

        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://localhost:7226/")
        };

        var session = new AuthSession(
            http,
            new MemoryStore(),
            TimeProvider.System);

        await session.LoginAsync(new LoginRequest
        {
            Email = "test@example.com",
            Password = "TestoweHaslo123!"
        });

        return new Rig(http, session, new ApiClient(http, session));
    }

    private static HttpResponseMessage Json<T>(
        HttpStatusCode status,
        T value)
    {
        return new HttpResponseMessage(status)
        {
            Content = JsonContent.Create(value)
        };
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<
            HttpRequestMessage,
            CancellationToken,
            Task<HttpResponseMessage>> _action;

        public StubHandler(
            Func<HttpRequestMessage, CancellationToken,
                Task<HttpResponseMessage>> action)
        {
            _action = action;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return _action(request, cancellationToken);
        }
    }

    private sealed class MemoryStore : IRefreshTokenStore
    {
        private string? _token;

        public Task<string?> ReadAsync() =>
            Task.FromResult(_token);

        public Task WriteAsync(string token)
        {
            _token = token;
            return Task.CompletedTask;
        }

        public Task ClearAsync()
        {
            _token = null;
            return Task.CompletedTask;
        }
    }

    private sealed record Rig(
        HttpClient Http,
        AuthSession Session,
        ApiClient Api) : IDisposable
    {
        public void Dispose()
        {
            Session.Dispose();
            Http.Dispose();
        }
    }
}