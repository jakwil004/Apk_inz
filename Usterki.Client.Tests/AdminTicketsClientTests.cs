using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Usterki.Client;
using Usterki.Client.Tickets;
using Usterki.Contracts.Auth;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class AdminTicketsClientTests
{
    [Fact]
    public void Query_EncodesSearchWithoutInjectingAnotherFilter()
    {
        const string search = "wyciek &Status=Closed + łazienka#?";
        var query = AdminTicketsClient.BuildQuery(new TicketListQuery
        {
            Search = search,
            Status = "New",
            Category = "Plumbing",
            Page = 2,
            PageSize = 1,
            Sort = "created_asc"
        });
        var values = ParseQuery(query);
        Assert.Equal(search, values["Search"]);
        Assert.Equal("New", values["Status"]);
        Assert.Equal("Plumbing", values["Category"]);
        Assert.Equal("2", values["Page"]);
        Assert.Equal("1", values["PageSize"]);
        Assert.Equal("created_asc", values["Sort"]);
        Assert.Equal(6, values.Count);
    }

    [Fact]
    public void Query_RejectsConflictingAssignmentFilters()
    {
        Assert.Throws<ValidationException>(() => AdminTicketsClient.BuildQuery(new TicketListQuery
        {
            UnassignedOnly = true,
            AssignedTechnicianId = Guid.NewGuid()
        }));
    }

    [Fact]
    public void Query_PreservesPropertyScope_AndNormalizesDatesToUtc()
    {
        var building = Guid.NewGuid();
        var unit = Guid.NewGuid();
        var values = ParseQuery(AdminTicketsClient.BuildQuery(new TicketListQuery
        {
            BuildingId = building,
            UnitId = unit,
            CreatedFromUtc = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.FromHours(1)),
            CreatedToUtc = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.FromHours(1))
        }));
        Assert.Equal(building.ToString("D"), values["BuildingId"]);
        Assert.Equal(unit.ToString("D"), values["UnitId"]);
        Assert.Equal("2026-12-09T09:00:00.0000000+00:00", values["CreatedFromUtc"]);
        Assert.Equal("2026-12-10T09:00:00.0000000+00:00", values["CreatedToUtc"]);
    }

    [Fact]
    public async Task ChangeStatus_UsesPatchAndTheDisplayedVersion()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        await rig.Tickets.ChangeStatusAsync(Rig.OrganizationId, Rig.TicketId,
            new ChangeTicketStatusRequest
            {
                Status = "InProgress",
                Reason = "  Rozpoczęcie naprawy.  ",
                ExpectedVersion = 7
            });
        var sent = Assert.Single(rig.Server.Sent);
        Assert.Equal(HttpMethod.Patch, sent.Method);
        Assert.Equal($"/api/organizations/{Rig.OrganizationId:D}/tickets/{Rig.TicketId:D}/status", sent.Path);
        Assert.Equal("Bearer", sent.Scheme);
        Assert.Equal("test-access", sent.Bearer);
        using var body = JsonDocument.Parse(sent.Body!);
        Assert.Equal(7, body.RootElement.GetProperty("expectedVersion").GetInt64());
        Assert.Equal("InProgress", body.RootElement.GetProperty("status").GetString());
        Assert.Equal("Rozpoczęcie naprawy.", body.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Unassign_UsesPutAndJsonNull()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        await rig.Tickets.ChangeAssignmentAsync(Rig.OrganizationId, Rig.TicketId,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = null,
                Reason = "Zmiana wykonawcy.",
                ExpectedVersion = 7
            });
        var sent = Assert.Single(rig.Server.Sent);
        Assert.Equal(HttpMethod.Put, sent.Method);
        Assert.EndsWith("/assignment", sent.Path);
        using var body = JsonDocument.Parse(sent.Body!);
        Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("technicianId").ValueKind);
        Assert.Equal(7, body.RootElement.GetProperty("expectedVersion").GetInt64());
    }

    [Fact]
    public async Task ChangeStatus_RejectsWhitespaceReasonBeforeSending()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        await Assert.ThrowsAsync<ValidationException>(() => rig.Tickets.ChangeStatusAsync(
            Rig.OrganizationId, Rig.TicketId,
            new ChangeTicketStatusRequest { Status = "InProgress", Reason = "   ", ExpectedVersion = 7 }));
        Assert.Empty(rig.Server.Sent);
    }

    [Fact]
    public async Task Unauthorized_ThrowsSessionExpiredAndClearsSession()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => Problem(HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<SessionExpiredException>(() =>
            rig.Tickets.GetTicketAsync(Rig.OrganizationId, Rig.TicketId));
        Assert.Null(rig.Session.User);
        Assert.Null(await rig.Store.ReadAsync());
        Assert.Single(rig.Server.Sent);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    public async Task RejectedWrite_DoesNotRetryOrClearSession(HttpStatusCode status)
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => Problem(status);
        var exception = await Assert.ThrowsAsync<ApiRequestException>(() =>
            rig.Tickets.ChangeStatusAsync(Rig.OrganizationId, Rig.TicketId,
                new ChangeTicketStatusRequest { Status = "InProgress", Reason = "Naprawa.", ExpectedVersion = 7 }));
        Assert.Equal(status, exception.StatusCode);
        Assert.NotNull(rig.Session.User);
        Assert.Single(rig.Server.Sent);
    }

    [Fact]
    public async Task ServerErrorOnWrite_IsUncertainAndIsNotRetried()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => Problem(HttpStatusCode.ServiceUnavailable);
        await Assert.ThrowsAsync<ApiWriteUncertainException>(() => rig.Tickets.AddCommentAsync(
            Rig.TicketId, new CreateTicketCommentRequest { Content = "Serwisant przyjdzie jutro." }));
        Assert.Single(rig.Server.Sent);
        Assert.NotNull(rig.Session.User);
    }

    [Fact]
    public async Task BrokenResponseAfterWrite_IsUncertainAndIsNotRetried()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("{", Encoding.UTF8, "application/json")
        };
        await Assert.ThrowsAsync<ApiWriteUncertainException>(() => rig.Tickets.AddCommentAsync(
            Rig.TicketId, new CreateTicketCommentRequest { Content = "Naprawa została zgłoszona." }));
        Assert.Single(rig.Server.Sent);
    }

    [Fact]
    public async Task NullJsonAfterWrite_IsUncertainAndIsNotRetried()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => new HttpResponseMessage(HttpStatusCode.Created)
        {
            Content = new StringContent("null", Encoding.UTF8, "application/json")
        };
        await Assert.ThrowsAsync<ApiWriteUncertainException>(() => rig.Tickets.AddCommentAsync(
            Rig.TicketId, new CreateTicketCommentRequest { Content = "Termin naprawy." }));
        Assert.Single(rig.Server.Sent);
    }

    [Fact]
    public async Task TicketList_PreservesServerPaginationAndSendsFilters()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => Json(new PagedResponse<TicketResponse>(new[] { Rig.Ticket() }, 2, 1, 2));
        var result = await rig.Tickets.GetTicketsAsync(Rig.OrganizationId, new TicketListQuery
        {
            Page = 2,
            PageSize = 1,
            Status = "InProgress",
            Search = "wyciek & kran"
        });
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(2, result.Page);
        Assert.Equal(1, result.PageSize);
        Assert.Single(result.Items);
        var sent = Assert.Single(rig.Server.Sent);
        Assert.Equal(HttpMethod.Get, sent.Method);
        Assert.Equal($"/api/organizations/{Rig.OrganizationId:D}/tickets", sent.Path);
        Assert.Equal("wyciek & kran", ParseQuery(sent.Query.TrimStart('?'))["Search"]);
    }

    [Fact]
    public async Task TechnicianLookup_UsesOrganizationAndUserFilter()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        var technician = new TicketAssigneeOptionResponse(Guid.NewGuid(), "Jan Serwisant", "tech@example.test");
        rig.Server.Respond = _ => Json(new PagedResponse<TicketAssigneeOptionResponse>(new[] { technician }, 1, 1, 1));
        var result = await rig.Tickets.FindTechnicianAsync(Rig.OrganizationId, technician.UserId);
        Assert.NotNull(result);
        Assert.Equal(technician.UserId, result!.UserId);
        var sent = Assert.Single(rig.Server.Sent);
        Assert.Equal($"/api/organizations/{Rig.OrganizationId:D}/ticket-assignees", sent.Path);
        Assert.Equal(technician.UserId.ToString("D"), ParseQuery(sent.Query.TrimStart('?'))["UserId"]);
    }

    [Fact]
    public async Task GetTicket_RejectsResponseFromAnotherOrganization()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        rig.Server.Respond = _ => Json(Rig.Ticket() with { OrganizationId = Guid.NewGuid() });
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            rig.Tickets.GetTicketAsync(Rig.OrganizationId, Rig.TicketId));
    }

    [Fact]
    public async Task Comment_UsesPost_AndAccepts201()
    {
        using var rig = new Rig();
        await rig.LoginAsync();
        var comment = new TicketCommentResponse(Guid.NewGuid(), Rig.TicketId, Rig.UserId,
            "Anna Testowa", "Termin naprawy potwierdzony.", DateTime.UtcNow);
        rig.Server.Respond = _ => Json(comment, HttpStatusCode.Created);
        var result = await rig.Tickets.AddCommentAsync(Rig.TicketId,
            new CreateTicketCommentRequest { Content = "  Termin naprawy potwierdzony.  " });
        Assert.Equal(comment.Id, result.Id);
        var sent = Assert.Single(rig.Server.Sent);
        Assert.Equal(HttpMethod.Post, sent.Method);
        Assert.Equal($"/api/tickets/{Rig.TicketId:D}/comments", sent.Path);
        using var body = JsonDocument.Parse(sent.Body!);
        Assert.Equal(comment.Content, body.RootElement.GetProperty("content").GetString());
    }

    private static Dictionary<string, string> ParseQuery(string query) => query.Split('&')
        .Select(part => part.Split('=', 2))
        .ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1]));

    private static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private static HttpResponseMessage Problem(HttpStatusCode status) => Json(new
    {
        status = (int)status,
        title = "Odmowa operacji",
        detail = "Operacja została odrzucona.",
        code = status == HttpStatusCode.Conflict ? "ticket_version_conflict" : "access_error"
    }, status);

    private sealed class Rig : IDisposable
    {
        public static readonly Guid OrganizationId = Guid.Parse("83e4bbf7-2627-431c-b82e-8ff3dc4a2811");
        public static readonly Guid TicketId = Guid.Parse("83e4bbf7-2627-431c-b82e-8ff3dc4a2812");
        public static readonly Guid UserId = Guid.Parse("83e4bbf7-2627-431c-b82e-8ff3dc4a2813");
        public FakeServer Server { get; } = new();
        public MemoryStore Store { get; } = new();
        private readonly HttpClient _http;
        public AuthSession Session { get; }
        public AdminTicketsClient Tickets { get; }

        public Rig()
        {
            _http = new HttpClient(Server) { BaseAddress = new Uri("https://localhost:7226/") };
            Session = new AuthSession(_http, Store, TimeProvider.System);
            Tickets = new AdminTicketsClient(new ApiClient(_http, Session));
        }

        public Task LoginAsync() => Session.LoginAsync(new LoginRequest
        {
            Email = "owner@example.test",
            Password = "TestPassword123!"
        });

        public static TicketResponse Ticket() => new(TicketId, OrganizationId,
            Guid.Parse("83e4bbf7-2627-431c-b82e-8ff3dc4a2814"),
            Guid.Parse("83e4bbf7-2627-431c-b82e-8ff3dc4a2815"),
            "12", UserId, "Wyciek", "Opis usterki", "Łazienka", "Plumbing", "InProgress",
            DateTime.UtcNow, 8, null);

        public void Dispose() { Session.Dispose(); _http.Dispose(); }
    }

    private sealed record SentRequest(HttpMethod Method, string Path, string Query, string? Body, string? Scheme, string? Bearer);

    private sealed class FakeServer : HttpMessageHandler
    {
        public List<SentRequest> Sent { get; } = [];
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => Json(Rig.Ticket());

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/auth/login")
            {
                return Json(new AuthResponse("test-access", DateTime.UtcNow.AddMinutes(15),
                    new string('r', 64), DateTime.UtcNow.AddDays(7)));
            }
            if (path == "/api/auth/me")
            {
                return Json(new CurrentUserResponse(Rig.UserId, "owner@example.test", "Anna", "Testowa",
                    new[] { new OrganizationMembershipResponse(Rig.OrganizationId, "Organizacja", "Owner") }));
            }
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(token);
            Sent.Add(new SentRequest(request.Method, path, request.RequestUri.Query, body,
                request.Headers.Authorization?.Scheme, request.Headers.Authorization?.Parameter));
            return Respond(request);
        }
    }

    private sealed class MemoryStore : IRefreshTokenStore
    {
        private string? _token;
        public Task<string?> ReadAsync() => Task.FromResult(_token);
        public Task WriteAsync(string token) { _token = token; return Task.CompletedTask; }
        public Task ClearAsync() { _token = null; return Task.CompletedTask; }
    }
}
