using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Usterki.Contracts.Auth;
using Usterki.Contracts.Common;
using Usterki.Contracts.Notifications;
using Usterki.Contracts.Organizations;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Residents;
using Usterki.Contracts.Technicians;
using Usterki.Contracts.Tickets;
using Usterki.Domain.Entities;
using Usterki.Domain.Enums;
using Usterki.Infrastructure.Notifications;
using Usterki.Infrastructure.Persistence;
using Usterki.IntegrationTests.Infrastructure;
using Xunit;

namespace Usterki.IntegrationTests;

public partial class SecurityIntegrationTests : IDisposable
{
    private const string TestPassword = "TestoweHaslo123!";

    private readonly TestApiFactory _factory;
    private readonly HttpClient _client;
    private sealed class RecordingPushSender : IPushSender
    {
        public List<Guid> SentNotifications { get; } = [];

        public Task<PushSendResult> SendAsync(
            string firebaseInstallationId,
            Guid notificationId,
            CancellationToken cancellationToken)
        {
            SentNotifications.Add(notificationId);

            return Task.FromResult(PushSendResult.Accepted);
        }
    }
    public SecurityIntegrationTests()
    {

        _factory = new TestApiFactory();

        _client = _factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });
    }
    private async Task<TicketResponse> CreateTicketForAsync(
    TestOwner resident,
    Guid unitId)
    {
        UseToken(resident.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            $"/api/units/{unitId}/tickets",
            ValidTicketRequest());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return await ReadAsync<TicketResponse>(response);
    }

    private async Task AddTechnicianAsync(
    TestOwner owner,
    TestOwner technician)
    {
        UseToken(owner.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            $"/api/organizations/{owner.OrganizationId}/technicians",
            new AddTechnicianRequest
            {
                Email = technician.Email
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private async Task<(
    TestOwner Owner,
    TestOwner Resident,
    BuildingResponse Building,
    UnitResponse Unit)> CreateTicketScenarioAsync()
    {
        var owner = await RegisterAndLoginAsync();
        var resident = await RegisterAndLoginAsync();

        var building = await CreateBuildingAsync(owner);

        var response = await _client.PostAsJsonAsync(
            $"{BuildingsUrl(owner.OrganizationId)}/{building.Id}/units",
            new CreateUnitRequest
            {
                Number = "1",
                Floor = 1
            });




        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var unit = await ReadAsync<UnitResponse>(response);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        db.OrganizationMemberships.Add(new OrganizationMembership
        {
            OrganizationId = owner.OrganizationId,
            UserId = resident.UserId,
            Role = OrganizationRole.Resident,
            IsActive = true
        });

        db.UnitResidents.Add(new UnitResident
        {
            UnitId = unit.Id,
            UserId = resident.UserId,
            IsActive = true
        });

        await db.SaveChangesAsync();

        return (owner, resident, building, unit);
    }

    private static CreateTicketRequest ValidTicketRequest()
    {
        return new CreateTicketRequest
        {
            Title = "Testowe zgłoszenie",
            Description = "Testowa treść zgłoszenia",
            LocationDetails = "Łazienka",
            Category = "Plumbing"
        };
    }

    [Fact]
    public async Task Buildings_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _client.GetAsync(
            BuildingsUrl(Guid.NewGuid()));

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Theory]
    [InlineData(OrganizationRole.Owner, HttpStatusCode.OK)]
    [InlineData(OrganizationRole.Manager, HttpStatusCode.OK)]
    [InlineData(OrganizationRole.Resident, HttpStatusCode.Forbidden)]
    [InlineData(OrganizationRole.Technician, HttpStatusCode.Forbidden)]
    public async Task Buildings_UsesCurrentOrganizationRole(
        OrganizationRole role,
        HttpStatusCode expectedStatus)
    {
        var owner = await RegisterAndLoginAsync();

        //JWT sprawdzenie czy uprawnienia są odczytywane z bazy
        await ChangeMembershipAsync(owner, role, isActive: true);

        UseToken(owner.Auth.AccessToken);

        var response = await _client.GetAsync(
            BuildingsUrl(owner.OrganizationId));

        Assert.Equal(expectedStatus, response.StatusCode);
    }
    [Fact]
    public async Task Technician_CannotAssignTicketToHimself()
    {
        //test sprawdzający czy serwisant nie może samodzielnie przydzielić sobie zgłoszenia
        var scenario = await CreateTicketScenarioAsync();
        var technician = await RegisterAndLoginAsync();

        await AddTechnicianAsync(scenario.Owner, technician);

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(technician.Auth.AccessToken);

        var response = await _client.PutAsJsonAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment",
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = technician.UserId,
                Reason = "Próba samodzielnego przydziału.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stored = await db.Tickets
            .AsNoTracking()
            .SingleAsync(item => item.Id == ticket.Id);

        Assert.Null(stored.AssignedTechnicianId);
    }
    [Fact]
    public async Task Assignment_RejectsForeignTechnician_AndStaleVersion()
    {
        //test sprawdzający czy przydzielenie serwisanta z innej organizacji jest odrzucane, a także czy próba usunięcia przydziału ze starą wersją zgłoszenia jest odrzucana
        var scenario = await CreateTicketScenarioAsync();

        var foreignOwner = await RegisterAndLoginAsync();
        var foreignTechnician = await RegisterAndLoginAsync();
        var localTechnician = await RegisterAndLoginAsync();

        await AddTechnicianAsync(foreignOwner, foreignTechnician);
        await AddTechnicianAsync(scenario.Owner, localTechnician);

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Owner.Auth.AccessToken);

        var url =
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment";

        var foreignAssignment = await _client.PutAsJsonAsync(
            url,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = foreignTechnician.UserId,
                Reason = "Niedozwolony przydział.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(
            HttpStatusCode.BadRequest,
            foreignAssignment.StatusCode);

        var problem = await ReadAsync<ApiProblemResponse>(foreignAssignment);

        Assert.Equal("technician_not_available", problem.Code);

        var validAssignment = await _client.PutAsJsonAsync(
            url,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = localTechnician.UserId,
                Reason = "Prawidłowy przydział.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.OK, validAssignment.StatusCode);

        var staleRemoval = await _client.PutAsJsonAsync(
            url,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = null,
                Reason = "Próba ze starą wersją.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.Conflict, staleRemoval.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var stored = await db.Tickets
            .AsNoTracking()
            .SingleAsync(item => item.Id == ticket.Id);

        Assert.Equal(localTechnician.UserId, stored.AssignedTechnicianId);

        var historyCount = await db.TicketAssignmentHistories.CountAsync(
            item => item.TicketId == ticket.Id);

        Assert.Equal(1, historyCount);
    }
    [Fact]
    public async Task Assignment_GrantsTechnicianAccess_AndRemovalRevokesIt()
    {
        //test sprawdzający czy przydzielenie serwisanta do zgłoszenia umożliwia mu dostęp do zgłoszenia, a usunięcie przydziału odbiera dostęp
        var scenario = await CreateTicketScenarioAsync();
        var technician = await RegisterAndLoginAsync();

        await AddTechnicianAsync(scenario.Owner, technician);

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(technician.Auth.AccessToken);

        var beforeAssignment = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.NotFound, beforeAssignment.StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var url =
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment";

        var assignmentResponse = await _client.PutAsJsonAsync(
            url,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = technician.UserId,
                Reason = "Przydział testowy.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.OK, assignmentResponse.StatusCode);

        var assigned = await ReadAsync<TicketResponse>(assignmentResponse);

        Assert.Equal(technician.UserId, assigned.AssignedTechnicianId);
        Assert.Equal(ticket.Version + 1, assigned.Version);

        UseToken(technician.Auth.AccessToken);

        var details = await _client.GetAsync($"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, details.StatusCode);

        var comment = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new CreateTicketCommentRequest
            {
                Content = "Prace wykonane."
            });

        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var removal = await _client.PutAsJsonAsync(
            url,
            new ChangeTicketAssignmentRequest
            {
                TechnicianId = null,
                Reason = "Usunięcie przydziału.",
                ExpectedVersion = assigned.Version
            });

        Assert.Equal(HttpStatusCode.OK, removal.StatusCode);

        var historyResponse = await _client.GetAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment-history");

        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);

        var history =
            await ReadAsync<PagedResponse<TicketAssignmentHistoryResponse>>(
                historyResponse);

        Assert.Equal(2, history.TotalCount);

        Assert.Contains(history.Items, item =>
            item.PreviousTechnicianId == null &&
            item.NewTechnicianId == technician.UserId &&
            item.ChangedByUserId == scenario.Owner.UserId);

        Assert.Contains(history.Items, item =>
            item.PreviousTechnicianId == technician.UserId &&
            item.NewTechnicianId == null);

        UseToken(technician.Auth.AccessToken);

        var afterRemoval = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.NotFound, afterRemoval.StatusCode);

        var deniedComment = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new CreateTicketCommentRequest
            {
                Content = "Ten komentarz nie powinien zostać zapisany."
            });

        Assert.Equal(HttpStatusCode.NotFound, deniedComment.StatusCode);
    }
    [Fact]
    public async Task UnexpectedException_ReturnsSafeProblemDetails()
    {//test sprawdzający czy nie ujawnia się szczegółów wyjątku w odpowiedzi API
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddControllers()
                    .AddApplicationPart(
                        typeof(FailureProbeController).Assembly);
            });
        });

        using var client = factory.CreateClient(
            new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost"),
                AllowAutoRedirect = false
            });

        var response = await client.GetAsync("/_tests/failure");

        Assert.Equal(
            HttpStatusCode.InternalServerError,
            response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain("INTERNAL_TEST_MARKER_DO_NOT_EXPOSE", body);
        Assert.DoesNotContain("InvalidOperationException", body);

        var problem = await ReadAsync<ApiProblemResponse>(response);

        Assert.Equal("internal_error", problem.Code);
        Assert.Equal(500, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.TraceId));
    }

    [Fact]
    public async Task Resident_CannotCreateTicketForUnassignedUnit()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Owner.Auth.AccessToken);

        var secondUnitResponse = await _client.PostAsJsonAsync(
            $"{BuildingsUrl(scenario.Owner.OrganizationId)}" +
            $"/{scenario.Building.Id}/units",
            new CreateUnitRequest
            {
                Number = "2",
                Floor = 1
            });

        Assert.Equal(
            HttpStatusCode.Created,
            secondUnitResponse.StatusCode);

        var secondUnit = await ReadAsync<UnitResponse>(secondUnitResponse);

        UseToken(scenario.Resident.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            $"/api/units/{secondUnit.Id}/tickets",
            ValidTicketRequest());

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var exists = await db.Tickets.AnyAsync(
            ticket => ticket.UnitId == secondUnit.Id);

        Assert.False(exists);
    }
    [Fact]
    public async Task StatusChange_AddsHistory_AndRejectsStaleVersion()
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Owner.Auth.AccessToken);

        var url =
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/status";

        var changed = await _client.PatchAsJsonAsync(
            url,
            new ChangeTicketStatusRequest
            {
                Status = "InProgress",
                Reason = "Rozpoczęcie pracy.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);

        var updated = await ReadAsync<TicketResponse>(changed);

        Assert.Equal("InProgress", updated.Status);
        Assert.Equal(ticket.Version + 1, updated.Version);
        //próba zmiany statusu ze starej wersji
        var staleChange = await _client.PatchAsJsonAsync(
            url,
            new ChangeTicketStatusRequest
            {
                Status = "Resolved",
                Reason = "Próba zapisu ze starego widoku.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(HttpStatusCode.Conflict, staleChange.StatusCode);

        var conflictProblem = await ReadAsync<ApiProblemResponse>(staleChange);
        Assert.Equal(
            "ticket_version_conflict",
            conflictProblem.Code);

        var historyResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}/status-history");

        Assert.Equal(HttpStatusCode.OK, historyResponse.StatusCode);

        var history =
            await ReadAsync<PagedResponse<TicketStatusHistoryResponse>>(
                historyResponse);
        //sprawdzamy czy historia zawiera wpisy o zmianach statusu
        Assert.Equal(2, history.TotalCount);

        Assert.Contains(history.Items, item =>
            item.FromStatus == null &&
            item.ToStatus == "New");

        Assert.Contains(history.Items, item =>
            item.FromStatus == "New" &&
            item.ToStatus == "InProgress" &&
            item.ChangedByUserId == scenario.Owner.UserId);

        var detailsResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);

        var details = await ReadAsync<TicketResponse>(detailsResponse);

        Assert.Equal("InProgress", details.Status);
        Assert.Equal(updated.Version, details.Version);
    }
    [Fact]
    public async Task StatusChange_EnforcesRoleAndAllowedTransitions()
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        var url =
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/status";
        //próba zmiany statusu przez mieszkańca
        var residentChange = await _client.PatchAsJsonAsync(
            url,
            new ChangeTicketStatusRequest
            {
                Status = "InProgress",
                Reason = "Próba mieszkańca.",
                ExpectedVersion = ticket.Version
            });

        Assert.Equal(
            HttpStatusCode.Forbidden,
            residentChange.StatusCode);
        
        UseToken(scenario.Owner.Auth.AccessToken);
        //próba zmiany statusu z New do Closed pomijając InProgress i Resolved
        var invalidTransition = await _client.PatchAsJsonAsync(
            url,
            new ChangeTicketStatusRequest
            {
                Status = "Closed",
                Reason = "Niedozwolone pominięcie realizacji.",
                ExpectedVersion = ticket.Version
            });
        //sprawdzenie czy niedozwolona zmiana statusu nie zmienia wersji encji
        Assert.Equal(
            HttpStatusCode.BadRequest,
            invalidTransition.StatusCode);

        var detailsResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, detailsResponse.StatusCode);

        var details = await ReadAsync<TicketResponse>(detailsResponse);

        Assert.Equal("New", details.Status);
        Assert.Equal(ticket.Version, details.Version);
    }
    [Fact]
    public async Task Comments_AreSharedWithOwner_ButHiddenFromOtherUsers()
    {
        var scenario = await CreateTicketScenarioAsync();
        var outsider = await RegisterAndLoginAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        var url = $"/api/tickets/{ticket.Id}/comments";

        var residentComment = await _client.PostAsJsonAsync(
            url,
            new CreateTicketCommentRequest
            {
                Content = "Jestem dostępny po godzinie 16."
            });

        Assert.Equal(
            HttpStatusCode.Created,
            residentComment.StatusCode);

        var residentResult =
            await ReadAsync<TicketCommentResponse>(residentComment);

        Assert.Equal(scenario.Resident.UserId, residentResult.AuthorId);

        UseToken(scenario.Owner.Auth.AccessToken);
        //próba odczytu komentarzy przez właściciela organizacji
        var ownerComment = await _client.PostAsJsonAsync(
            url,
            new CreateTicketCommentRequest
            {
                Content = "Dziękuję za informację."
            });

        Assert.Equal(HttpStatusCode.Created, ownerComment.StatusCode);

        var ownerResult =
            await ReadAsync<TicketCommentResponse>(ownerComment);

        Assert.Equal(scenario.Owner.UserId, ownerResult.AuthorId);

        UseToken(outsider.Auth.AccessToken);

        var forbiddenRead = await _client.GetAsync(url);

        Assert.Equal(
            HttpStatusCode.NotFound,
            forbiddenRead.StatusCode);
        //próba dodania komentarza przez osobę niepowiązaną z organizacją
        var forbiddenWrite = await _client.PostAsJsonAsync(
            url,
            new CreateTicketCommentRequest
            {
                Content = "Niedozwolony komentarz."
            });

        Assert.Equal(
            HttpStatusCode.NotFound,
            forbiddenWrite.StatusCode);

        UseToken(scenario.Resident.Auth.AccessToken);

        var commentsResponse = await _client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, commentsResponse.StatusCode);

        var comments =
            await ReadAsync<PagedResponse<TicketCommentResponse>>(
                commentsResponse);

        Assert.Equal(2, comments.TotalCount);
    }

    [Fact]
    public async Task InactiveUnitAssignment_RemovesResidentTicketAccess()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Resident.Auth.AccessToken);

        var created = await _client.PostAsJsonAsync(
            $"/api/units/{scenario.Unit.Id}/tickets",
            ValidTicketRequest());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var ticket = await ReadAsync<TicketResponse>(created);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var assignment = await db.UnitResidents.SingleAsync(
                assignment =>
                    assignment.UnitId == scenario.Unit.Id &&
                    assignment.UserId == scenario.Resident.UserId);

            assignment.IsActive = false;

            await db.SaveChangesAsync();
        }

        var details = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.NotFound, details.StatusCode);

        var anotherCreate = await _client.PostAsJsonAsync(
            $"/api/units/{scenario.Unit.Id}/tickets",
            ValidTicketRequest());

        Assert.Equal(HttpStatusCode.NotFound, anotherCreate.StatusCode);

        //zgłoszenie pozostaje widoczne dla właściciela
        UseToken(scenario.Owner.Auth.AccessToken);

        var ownerDetails = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, ownerDetails.StatusCode);
    }

    [Fact]
    public async Task Ticket_IsVisibleToReporterAndOwner_ButNotOtherResident()
    {
        var scenario = await CreateTicketScenarioAsync();
        var otherResident = await RegisterAndLoginAsync();

        //drugi mieszkaniec
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrganizationId = scenario.Owner.OrganizationId,
                UserId = otherResident.UserId,
                Role = OrganizationRole.Resident,
                IsActive = true
            });

            db.UnitResidents.Add(new UnitResident
            {
                UnitId = scenario.Unit.Id,
                UserId = otherResident.UserId,
                IsActive = true
            });

            await db.SaveChangesAsync();
        }

        UseToken(scenario.Resident.Auth.AccessToken);

        var created = await _client.PostAsJsonAsync(
            $"/api/units/{scenario.Unit.Id}/tickets",
            ValidTicketRequest());

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var ticket = await ReadAsync<TicketResponse>(created);

        Assert.Equal("New", ticket.Status);
        Assert.Equal(scenario.Resident.UserId, ticket.ReporterId);
        Assert.Equal(scenario.Owner.OrganizationId, ticket.OrganizationId);

        var reporterResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, reporterResponse.StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var ownerResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);

        var organizationResponse = await _client.GetAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}/tickets");

        Assert.Equal(HttpStatusCode.OK, organizationResponse.StatusCode);

        var organizationTickets =
            await ReadAsync<PagedResponse<TicketResponse>>(
                organizationResponse);

        Assert.Equal(ticket.Id, Assert.Single(organizationTickets.Items).Id);

        UseToken(otherResident.Auth.AccessToken);

        var otherResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.NotFound, otherResponse.StatusCode);

        var otherMineResponse = await _client.GetAsync("/api/tickets/mine");

        Assert.Equal(HttpStatusCode.OK, otherMineResponse.StatusCode);

        var otherMine =
            await ReadAsync<PagedResponse<TicketResponse>>(otherMineResponse);

        Assert.Empty(otherMine.Items);
    }

    [Fact]
    public async Task InactiveMembership_DeniesAccess_WithExistingJwt()
    {
        var owner = await RegisterAndLoginAsync();

        await ChangeMembershipAsync(
            owner,
            OrganizationRole.Owner,
            isActive: false);

        UseToken(owner.Auth.AccessToken);

        var response = await _client.GetAsync(
            BuildingsUrl(owner.OrganizationId));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            response.StatusCode);
    }
    [Fact]
    public async Task GetMine_FiltersAndPaginatesTickets()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Resident.Auth.AccessToken);

        for (var i = 1; i <= 2; i++)
        {
            var request = new CreateTicketRequest
            {
                Title = $"Wyciek pod umywalką {i}",
                Description = "Woda kapie z połączenia syfonu.",
                LocationDetails = "Łazienka",
                Category = "Plumbing"
            };

            var createResponse = await _client.PostAsJsonAsync(
                $"/api/units/{scenario.Unit.Id}/tickets",
                request);

            Assert.Equal(
                HttpStatusCode.Created,
                createResponse.StatusCode);

            var created = await ReadAsync<TicketResponse>(createResponse);

            Assert.Equal("New", created.Status);
            Assert.Equal("Plumbing", created.Category);
            Assert.Equal(scenario.Resident.UserId, created.ReporterId);
            Assert.Contains("Wyciek", created.Title);
        }

        var response = await _client.GetAsync(
            "/api/tickets/mine" +
            "?Status=New" +
            "&Category=Plumbing" +
            "&Search=wyciek" +
            "&Page=2" +
            "&PageSize=1" +
            "&Sort=created_asc");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await ReadAsync<PagedResponse<TicketResponse>>(
            response);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Page);
        Assert.Equal(1, page.PageSize);
        Assert.Single(page.Items);

        Assert.All(page.Items, ticket =>
        {
            Assert.Equal("New", ticket.Status);
            Assert.Equal("Plumbing", ticket.Category);
            Assert.Equal(scenario.Resident.UserId, ticket.ReporterId);
        });

        var excludedResponse = await _client.GetAsync(
            "/api/tickets/mine?Category=Electrical");

        Assert.Equal(
            HttpStatusCode.OK,
            excludedResponse.StatusCode);

        var excludedPage =
            await ReadAsync<PagedResponse<TicketResponse>>(
                excludedResponse);

        Assert.Equal(0, excludedPage.TotalCount);
        Assert.Empty(excludedPage.Items);
    }

    [Fact]
    public async Task GetMine_ForeignUnitFilter_ReturnsEmptyPage()
    {
        //test sprawdzający czy filtr UnitId nie ujawnia zgłoszeń z innych lokali
        var first = await CreateTicketScenarioAsync();
        var second = await CreateTicketScenarioAsync();

        await CreateTicketForAsync(
            first.Resident,
            first.Unit.Id);

        await CreateTicketForAsync(
            second.Resident,
            second.Unit.Id);

        UseToken(first.Resident.Auth.AccessToken);

        var response = await _client.GetAsync(
            $"/api/tickets/mine?UnitId={second.Unit.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page = await ReadAsync<PagedResponse<TicketResponse>>(
            response);

        Assert.Equal(0, page.TotalCount);
        Assert.Empty(page.Items);
    }

    [Theory]
    [InlineData("Status=1")]
    [InlineData("Category=Unknown")]
    [InlineData("Sort=random")]
    [InlineData("PageSize=101")]
    [InlineData(
    "UnassignedOnly=true&AssignedTechnicianId=" +
    "11111111-1111-1111-1111-111111111111")]
    [InlineData(
    "CreatedFromUtc=2026-12-01T00:00:00Z&" +
    "CreatedToUtc=2026-11-01T00:00:00Z")]
    public async Task GetMine_InvalidFilters_ReturnsBadRequest(
    string queryString)
    {
        var user = await RegisterAndLoginAsync();

        UseToken(user.Auth.AccessToken);

        var response = await _client.GetAsync(
            $"/api/tickets/mine?{queryString}");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task Owner_CannotAccessAnotherOrganizationsBuilding()
    {
        var ownerA = await RegisterAndLoginAsync();
        var ownerB = await RegisterAndLoginAsync();

        var buildingB = await CreateBuildingAsync(ownerB);

        UseToken(ownerA.Auth.AccessToken);

        //próba dostępu do organizacji
        var foreignOrganizationResponse = await _client.GetAsync(
            BuildingsUrl(ownerB.OrganizationId));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            foreignOrganizationResponse.StatusCode);

        //próba zapisu do organizacji
        var foreignCreateResponse = await _client.PostAsJsonAsync(
            BuildingsUrl(ownerB.OrganizationId),
            BuildingRequest());

        Assert.Equal(
            HttpStatusCode.Forbidden,
            foreignCreateResponse.StatusCode);

        //własna organizacja w URL ale zły identyfikator budynku
        var mixedPath =
            $"{BuildingsUrl(ownerA.OrganizationId)}/{buildingB.Id}";

        var mixedGetResponse = await _client.GetAsync(mixedPath);

        Assert.Equal(
            HttpStatusCode.NotFound,
            mixedGetResponse.StatusCode);

        //próba dodania lokalu do cudzego budynku pod adresem własnej organizacji
        var mixedCreateResponse = await _client.PostAsJsonAsync(
            $"{mixedPath}/units",
            new CreateUnitRequest
            {
                Number = "NIEDOZWOLONY",
                Floor = 1
            });

        Assert.Equal(
            HttpStatusCode.NotFound,
            mixedCreateResponse.StatusCode);

        //brak w bazie
        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var unexpectedUnitExists = await db.Units.AnyAsync(
            unit => unit.BuildingId == buildingB.Id);

        Assert.False(unexpectedUnitExists);

        var buildingsInB = await db.Buildings.CountAsync(
            building =>
                building.OrganizationId == ownerB.OrganizationId);

        Assert.Equal(1, buildingsInB);
    }

    [Fact]
    public async Task DuplicateUnitNumber_ReturnsConflict_AndDoesNotDuplicate()
    {
        var owner = await RegisterAndLoginAsync();
        var building = await CreateBuildingAsync(owner);

        UseToken(owner.Auth.AccessToken);

        var url =
            $"{BuildingsUrl(owner.OrganizationId)}/{building.Id}/units";

        var request = new CreateUnitRequest
        {
            Number = "12A",
            Floor = 2
        };

        var first = await _client.PostAsJsonAsync(url, request);
        var second = await _client.PostAsJsonAsync(url, request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var count = await db.Units.CountAsync(
            unit =>
                unit.BuildingId == building.Id &&
                unit.Number == "12A");

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ReusedRefreshToken_RevokesEntireSession()
    {
        var owner = await RegisterAndLoginAsync();

        _client.DefaultRequestHeaders.Authorization = null;

        var firstRefresh = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest
            {
                RefreshToken = owner.Auth.RefreshToken
            });

        Assert.Equal(HttpStatusCode.OK, firstRefresh.StatusCode);

        var rotated = await ReadAsync<AuthResponse>(firstRefresh);

        Assert.NotEqual(
            owner.Auth.RefreshToken,
            rotated.RefreshToken);

        UseToken(rotated.AccessToken);

        var beforeReplay = await _client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, beforeReplay.StatusCode);

        _client.DefaultRequestHeaders.Authorization = null;

        var replay = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest
            {
                RefreshToken = owner.Auth.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            replay.StatusCode);

        UseToken(rotated.AccessToken);

        var afterReplay = await _client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            afterReplay.StatusCode);

        _client.DefaultRequestHeaders.Authorization = null;

        var newRefreshAfterReplay = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest
            {
                RefreshToken = rotated.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            newRefreshAfterReplay.StatusCode);
    }
    [Fact]
    public async Task Invitation_WrongAccountCannotAccept_AndDoesNotConsumeToken()
    {
        var owner = await RegisterAndLoginAsync();
        var recipient = await RegisterAndLoginAsync();
        var otherUser = await RegisterAndLoginAsync();

        var building = await CreateBuildingAsync(owner);

        var unitsUrl =
            $"{BuildingsUrl(owner.OrganizationId)}/{building.Id}/units";

        var unitResponse = await _client.PostAsJsonAsync(
            unitsUrl,
            new CreateUnitRequest { Number = "10", Floor = 2 });

        Assert.Equal(HttpStatusCode.Created, unitResponse.StatusCode);

        var unit = await ReadAsync<UnitResponse>(unitResponse);

        var invitationResponse = await _client.PostAsJsonAsync(
            $"{unitsUrl}/{unit.Id}/invitations",
            new CreateResidentInvitationRequest
            {
                Email = recipient.Email
            });

        Assert.Equal(HttpStatusCode.Created, invitationResponse.StatusCode);

        var invitation =
            await ReadAsync<ResidentInvitationResponse>(invitationResponse);

        UseToken(otherUser.Auth.AccessToken);

        var rejected = await _client.PostAsJsonAsync(
            "/api/invitations/accept",
            new AcceptResidentInvitationRequest
            {
                Token = invitation.Token
            });

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        var otherUnitsResponse = await _client.GetAsync("/api/me/units");

        Assert.Equal(HttpStatusCode.OK, otherUnitsResponse.StatusCode);

        var otherUnits =
            await ReadAsync<PagedResponse<MyUnitResponse>>(otherUnitsResponse);

        Assert.Empty(otherUnits.Items);

        //próba tokenu z innego konta nie usuwa zaproszenia
        UseToken(recipient.Auth.AccessToken);

        var accepted = await _client.PostAsJsonAsync(
            "/api/invitations/accept",
            new AcceptResidentInvitationRequest
            {
                Token = invitation.Token
            });

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }
    [Fact]
    public async Task Invitation_GrantsOnlyInvitedUnit_AndCanBeUsedOnce()
    {
        var owner = await RegisterAndLoginAsync();

        //konto jest właścicielem organizacji i mieszkańcem w innej
        
        var resident = await RegisterAndLoginAsync();

        var building = await CreateBuildingAsync(owner);

        var unitsUrl =
            $"{BuildingsUrl(owner.OrganizationId)}/{building.Id}/units";

        var firstUnitResponse = await _client.PostAsJsonAsync(
            unitsUrl,
            new CreateUnitRequest { Number = "1", Floor = 1 });

        Assert.Equal(HttpStatusCode.Created, firstUnitResponse.StatusCode);

        var firstUnit = await ReadAsync<UnitResponse>(firstUnitResponse);

        var secondUnitResponse = await _client.PostAsJsonAsync(
            unitsUrl,
            new CreateUnitRequest { Number = "2", Floor = 1 });

        Assert.Equal(HttpStatusCode.Created, secondUnitResponse.StatusCode);

        var invitationResponse = await _client.PostAsJsonAsync(
            $"{unitsUrl}/{firstUnit.Id}/invitations",
            new CreateResidentInvitationRequest
            {
                Email = resident.Email
            });

        Assert.Equal(HttpStatusCode.Created, invitationResponse.StatusCode);

        var invitation =
            await ReadAsync<ResidentInvitationResponse>(invitationResponse);

        UseToken(resident.Auth.AccessToken);

        var accepted = await _client.PostAsJsonAsync(
            "/api/invitations/accept",
            new AcceptResidentInvitationRequest
            {
                Token = invitation.Token
            });

        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);

        var unitsResponse = await _client.GetAsync("/api/me/units");

        Assert.Equal(HttpStatusCode.OK, unitsResponse.StatusCode);

        var units = await ReadAsync<PagedResponse<MyUnitResponse>>(
            unitsResponse);

        var onlyUnit = Assert.Single(units.Items);

        Assert.Equal(firstUnit.Id, onlyUnit.UnitId);
        Assert.Equal(owner.OrganizationId, onlyUnit.OrganizationId);
        Assert.Equal(1, units.TotalCount);

        var managementResponse = await _client.GetAsync(
            BuildingsUrl(owner.OrganizationId));

        Assert.Equal(
            HttpStatusCode.Forbidden,
            managementResponse.StatusCode);

        var secondAccept = await _client.PostAsJsonAsync(
            "/api/invitations/accept",
            new AcceptResidentInvitationRequest
            {
                Token = invitation.Token
            });

        Assert.Equal(HttpStatusCode.BadRequest, secondAccept.StatusCode);
    }
    [Fact]
    public async Task Photo_ForeignOwnerCannotReadOrDelete()
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        var foreignOwner = await RegisterAndLoginAsync();

        UseToken(scenario.Resident.Auth.AccessToken);

        using var bitmap = new SkiaSharp.SKBitmap(20, 20);
        bitmap.Erase(SkiaSharp.SKColors.Blue);

        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(
            SkiaSharp.SKEncodedImageFormat.Png,
            100);

        using var form = new MultipartFormDataContent();

        var fileContent = new ByteArrayContent(encoded.ToArray());

        fileContent.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue(
                "image/png");

        form.Add(fileContent, "File", "test.png");

        var upload = await _client.PostAsync(
            $"/api/tickets/{ticket.Id}/photos",
            form);

        Assert.Equal(
            System.Net.HttpStatusCode.Created,
            upload.StatusCode);

        var photo = await ReadAsync<TicketPhotoResponse>(upload);

        var photoUrl =
            $"/api/tickets/{ticket.Id}/photos/{photo.Id}";

        try
        {
            UseToken(foreignOwner.Auth.AccessToken);

            var download = await _client.GetAsync(photoUrl);

            Assert.Equal(
                System.Net.HttpStatusCode.NotFound,
                download.StatusCode);

            var delete = await _client.DeleteAsync(photoUrl);

            Assert.Equal(
                System.Net.HttpStatusCode.NotFound,
                delete.StatusCode);

            //nieudana próba nie usunęła zdjęcia
            UseToken(scenario.Resident.Auth.AccessToken);

            var ownDownload = await _client.GetAsync(photoUrl);

            Assert.Equal(
                System.Net.HttpStatusCode.OK,
                ownDownload.StatusCode);

            Assert.Equal(
                "image/jpeg",
                ownDownload.Content.Headers.ContentType?.MediaType);
        }
        finally
        {
            UseToken(scenario.Resident.Auth.AccessToken);

            await _client.DeleteAsync(photoUrl);
        }
    }
    [Fact]
    public async Task MissingJwt_ReturnsProblemDetails_AndBearerChallenge()
    {//brak tokenu JWT w nagłówku autoryzacji
        _client.DefaultRequestHeaders.Authorization = null;

        var response = await _client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        Assert.Contains(
            response.Headers.WwwAuthenticate,
            header => header.Scheme == "Bearer");

        var problem = await ReadAsync<ApiProblemResponse>(response);

        Assert.Equal(401, problem.Status);
        Assert.Equal("unauthorized", problem.Code);
        Assert.Equal("/api/auth/me", problem.Instance);
        Assert.False(string.IsNullOrWhiteSpace(problem.TraceId));
    }

    [Fact]
    public async Task InvalidRegistration_ReturnsValidationProblemDetails()
    {//próba rejestracji z niepoprawnymi danymi
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest
            {
                FirstName = "",
                LastName = "Test",
                Email = "niepoprawny-email",
                Password = "123"
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var problem = await ReadAsync<ApiProblemResponse>(response);

        Assert.Equal("validation_failed", problem.Code);
        Assert.NotNull(problem.Errors);
        Assert.NotEmpty(problem.Errors!);
        Assert.False(string.IsNullOrWhiteSpace(problem.TraceId));
    }

    [Fact]
    public async Task ForeignOrganization_ReturnsForbiddenProblemDetails()
    {
        var ownerA = await RegisterAndLoginAsync();
        var ownerB = await RegisterAndLoginAsync();

        UseToken(ownerA.Auth.AccessToken);
        //próba dostępu do organizacji B przy użyciu tokenu właściciela organizacji A
        var response = await _client.GetAsync(
            BuildingsUrl(ownerB.OrganizationId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var problem = await ReadAsync<ApiProblemResponse>(response);

        Assert.Equal(403, problem.Status);
        Assert.Equal("forbidden", problem.Code);
        Assert.False(string.IsNullOrWhiteSpace(problem.TraceId));
    }
    [Fact]
    public async Task ExportCsv_FiltersTickets_AndDoesNotLeakOtherOrganization()
    {
        var first = await CreateTicketScenarioAsync();
        var second = await CreateTicketScenarioAsync();

        async Task<TicketResponse> CreateExportTicketAsync(
            TestOwner resident,
            Guid unitId,
            string category)
        {
            UseToken(resident.Auth.AccessToken);

            var response = await _client.PostAsJsonAsync(
                $"/api/units/{unitId}/tickets",
                new CreateTicketRequest
                {
                    Title = "Usterka do eksportu",
                    Description = "Opis testowego zgłoszenia.",
                    LocationDetails = "Łazienka",
                    Category = category
                });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return await ReadAsync<TicketResponse>(response);
        }

        var included = await CreateExportTicketAsync(
            first.Resident,
            first.Unit.Id,
            "Plumbing");

        var excludedByCategory = await CreateExportTicketAsync(
            first.Resident,
            first.Unit.Id,
            "Electrical");

        var foreignTicket = await CreateExportTicketAsync(
            second.Resident,
            second.Unit.Id,
            "Plumbing");

        UseToken(first.Owner.Auth.AccessToken);

        var response = await _client.GetAsync(
            $"/api/organizations/{first.Owner.OrganizationId}" +
            "/tickets/export/csv?Category=Plumbing");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(
            "text/csv",
            response.Content.Headers.ContentType?.MediaType);

        var content = await response.Content.ReadAsByteArrayAsync();
        var text = Encoding.UTF8.GetString(content);

        Assert.Contains(included.Id.ToString(), text);
        Assert.DoesNotContain(excludedByCategory.Id.ToString(), text);
        Assert.DoesNotContain(foreignTicket.Id.ToString(), text);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var audit = await db.TicketExportAudits
            .AsNoTracking()
            .SingleAsync(item =>
                item.OrganizationId == first.Owner.OrganizationId);

        Assert.Equal(first.Owner.UserId, audit.ExportedByUserId);
        Assert.Equal("CSV", audit.Format);
        Assert.Equal(1, audit.RowCount);

        var forbiddenResponse = await _client.GetAsync(
            $"/api/organizations/{second.Owner.OrganizationId}" +
            "/tickets/export/csv");

        Assert.Equal(
            HttpStatusCode.Forbidden,
            forbiddenResponse.StatusCode);
    }

    [Fact]
    public async Task Comment_CreatesNotification_ForOwnerButNotAuthor()
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Resident.Auth.AccessToken);

        var commentResponse = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new CreateTicketCommentRequest
            {
                Content = "Proszę o sprawdzenie usterki."
            });

        Assert.Equal(
            HttpStatusCode.Created,
            commentResponse.StatusCode);

        var residentResponse = await _client.GetAsync(
            "/api/notifications");

        Assert.Equal(HttpStatusCode.OK, residentResponse.StatusCode);

        var residentPage =
            await ReadAsync<PagedResponse<NotificationResponse>>(
                residentResponse);

        Assert.Empty(residentPage.Items);

        UseToken(scenario.Owner.Auth.AccessToken);

        var ownerResponse = await _client.GetAsync(
            "/api/notifications");

        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);

        var ownerPage =
            await ReadAsync<PagedResponse<NotificationResponse>>(
                ownerResponse);

        var notification = Assert.Single(ownerPage.Items);

        Assert.Equal(ticket.Id, notification.TicketId);
        Assert.Equal("CommentAdded", notification.Type);
        Assert.Null(notification.ReadAtUtc);

        var countBeforeResponse = await _client.GetAsync(
            "/api/notifications/unread-count");

        var countBefore =
            await ReadAsync<UnreadNotificationsCountResponse>(
                countBeforeResponse);

        Assert.Equal(1, countBefore.Count);

        var markResponse = await _client.PatchAsync(
            $"/api/notifications/{notification.Id}/read",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

        var repeatResponse = await _client.PatchAsync(
            $"/api/notifications/{notification.Id}/read",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, repeatResponse.StatusCode);

        var countAfterResponse = await _client.GetAsync(
            "/api/notifications/unread-count");

        var countAfter =
            await ReadAsync<UnreadNotificationsCountResponse>(
                countAfterResponse);

        Assert.Equal(0, countAfter.Count);

        var afterResponse = await _client.GetAsync(
            "/api/notifications");

        var afterPage =
            await ReadAsync<PagedResponse<NotificationResponse>>(
                afterResponse);

        Assert.NotNull(Assert.Single(afterPage.Items).ReadAtUtc);
    }
    [Fact]
    public async Task Notification_ForeignOwnerCannotMarkAsRead()
    {
        var scenario = await CreateTicketScenarioAsync();
        var foreignOwner = await RegisterAndLoginAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Resident.Auth.AccessToken);

        var commentResponse = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new CreateTicketCommentRequest
            {
                Content = "Nowa informacja o usterce."
            });

        Assert.Equal(
            HttpStatusCode.Created,
            commentResponse.StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var ownerResponse = await _client.GetAsync(
            "/api/notifications");

        var ownerPage =
            await ReadAsync<PagedResponse<NotificationResponse>>(
                ownerResponse);

        var notification = Assert.Single(ownerPage.Items);

        UseToken(foreignOwner.Auth.AccessToken);

        var foreignResponse = await _client.GetAsync(
            "/api/notifications");

        var foreignPage =
            await ReadAsync<PagedResponse<NotificationResponse>>(
                foreignResponse);

        Assert.Empty(foreignPage.Items);

        var markResponse = await _client.PatchAsync(
            $"/api/notifications/{notification.Id}/read",
            content: null);

        Assert.Equal(HttpStatusCode.NotFound, markResponse.StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var countResponse = await _client.GetAsync(
            "/api/notifications/unread-count");

        var count =
            await ReadAsync<UnreadNotificationsCountResponse>(
                countResponse);

        Assert.Equal(1, count.Count);
    }

    [Fact]
    public async Task Logout_RevokesOnlyCurrentSession()
    {
        var owner = await RegisterAndLoginAsync();

        //drugie logowanie tego samego użytkownika
        var secondLogin = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest
            {
                Email = owner.Email,
                Password = TestPassword
            });

        Assert.Equal(HttpStatusCode.OK, secondLogin.StatusCode);

        var secondSession = await ReadAsync<AuthResponse>(secondLogin);

        //wylogowanie sesji
        UseToken(owner.Auth.AccessToken);

        var logout = await _client.PostAsync(
            "/api/auth/logout",
            content: null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var firstSessionMe = await _client.GetAsync("/api/auth/me");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            firstSessionMe.StatusCode);

        //sesja tego samego konta nadal działa
        UseToken(secondSession.AccessToken);

        var secondSessionMe = await _client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, secondSessionMe.StatusCode);

        //test refresh tokenu wylogowanej sesji
        _client.DefaultRequestHeaders.Authorization = null;

        var firstSessionRefresh = await _client.PostAsJsonAsync(
            "/api/auth/refresh",
            new RefreshRequest
            {
                RefreshToken = owner.Auth.RefreshToken
            });

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            firstSessionRefresh.StatusCode);
    }
    [Fact]
    public async Task ExportPdf_ReturnsOwnTickets_AndCreatesAudit()
    {
        var first = await CreateTicketScenarioAsync();
        var second = await CreateTicketScenarioAsync();

        var ownTicket = await CreateTicketForAsync(
            first.Resident,
            first.Unit.Id);

        var foreignTicket = await CreateTicketForAsync(
            second.Resident,
            second.Unit.Id);

        UseToken(first.Owner.Auth.AccessToken);

        var url =
            $"/api/organizations/{first.Owner.OrganizationId}" +
            $"/tickets/export/pdf?UnitId={first.Unit.Id}";

        var response = await _client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Equal(
            "application/pdf",
            response.Content.Headers.ContentType?.MediaType);

        Assert.Equal(
            "attachment",
            response.Content.Headers.ContentDisposition?.DispositionType);

        var content = await response.Content.ReadAsByteArrayAsync();

        using var pdf = PdfDocument.Open(content);

        var text = string.Join(
            "\n",
            pdf.GetPages().Select(
                page => ContentOrderTextExtractor.GetText(page)));

        Assert.Contains(ownTicket.Id.ToString("D"), text);
        Assert.DoesNotContain(foreignTicket.Id.ToString("D"), text);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var audit = await db.TicketExportAudits
            .AsNoTracking()
            .SingleAsync(item =>
                item.OrganizationId == first.Owner.OrganizationId &&
                item.Format == "PDF");

        Assert.Equal(first.Owner.UserId, audit.ExportedByUserId);
        Assert.Equal(1, audit.RowCount);
        Assert.Contains(audit.Id.ToString("D"), text);

        UseToken(second.Owner.Auth.AccessToken);

        var forbiddenResponse = await _client.GetAsync(url);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            forbiddenResponse.StatusCode);
    }
    [Fact]
    public async Task TechnicianWork_ResidentCannotUseTechnicianOperations()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Resident.Auth.AccessToken);

        using var createResponse = await _client.PostAsJsonAsync(
            $"/api/units/{scenario.Unit.Id:D}/tickets",
            new CreateTicketRequest
            {
                Title = "Test dostępu serwisanta",
                Description = "Sprawdzenie ograniczeń operacji serwisanta.",
                LocationDetails = "Łazienka",
                Category = "Plumbing"
            });

        Assert.Equal(
            HttpStatusCode.Created,
            createResponse.StatusCode);

        var ticket = await ReadAsync<TicketResponse>(
            createResponse);

        using var detailsResponse = await _client.GetAsync(
            $"/api/technician/tickets/{ticket.Id:D}");

        Assert.Equal(
            HttpStatusCode.NotFound,
            detailsResponse.StatusCode);

        using var statusRequest = new HttpRequestMessage(
            HttpMethod.Patch,
            $"/api/technician/tickets/{ticket.Id:D}/status")
        {
            Content = JsonContent.Create(
                new ChangeTicketStatusRequest
                {
                    Status = "InProgress",
                    Reason = "Próba zmiany statusu przez mieszkańca.",
                    ExpectedVersion = ticket.Version
                })
        };

        using var statusResponse =
            await _client.SendAsync(statusRequest);

        Assert.Equal(
            HttpStatusCode.NotFound,
            statusResponse.StatusCode);

        using var currentResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id:D}");

        Assert.Equal(
            HttpStatusCode.OK,
            currentResponse.StatusCode);

        var current = await ReadAsync<TicketResponse>(
            currentResponse);

        Assert.Equal("New", current.Status);
        Assert.Equal(ticket.Version, current.Version);

        using var historyResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id:D}/status-history");

        Assert.Equal(
            HttpStatusCode.OK,
            historyResponse.StatusCode);

        var history =
            await ReadAsync<PagedResponse<TicketStatusHistoryResponse>>(
                historyResponse);

        Assert.Equal(1, history.TotalCount);
        Assert.Single(history.Items);
    }

    [Fact]
    public async Task GetResidentUnits_ReturnsOnlyOwnUnits()
    {
        var mine = await CreateTicketScenarioAsync();
        var other = await CreateTicketScenarioAsync();

        UseToken(mine.Resident.Auth.AccessToken);

        var response = await _client.GetAsync(
            "/api/me/units?Page=1&PageSize=20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var page =
            await ReadAsync<PagedResponse<MyUnitResponse>>(response);

        Assert.Equal(1, page.TotalCount);

        var unit = Assert.Single(page.Items);

        Assert.Equal(mine.Unit.Id, unit.UnitId);
        Assert.Equal(mine.Unit.Number, unit.Number);

        Assert.DoesNotContain(
            page.Items,
            item => item.UnitId == other.Unit.Id);
    }

    [Fact]
    public async Task GetResidentUnits_RejectsInvalidPagination()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Resident.Auth.AccessToken);

        var response = await _client.GetAsync(
            "/api/me/units?Page=0&PageSize=20");

        Assert.Equal(
            HttpStatusCode.BadRequest,
            response.StatusCode);
    }

    [Fact]
    public async Task GetResidentUnits_RequiresAuthentication()
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var response = await _client.GetAsync(
            "/api/me/units");

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PATCH")]
    public async Task TechnicianWork_RequiresAuthentication(
    string method)
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var ticketId = Guid.NewGuid();

        var path = method == "PATCH"
            ? $"/api/technician/tickets/{ticketId:D}/status"
            : $"/api/technician/tickets/{ticketId:D}";

        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            path);

        if (method == "PATCH")
        {
            request.Content = JsonContent.Create(
                new ChangeTicketStatusRequest
                {
                    Status = "InProgress",
                    Reason = "Rozpoczęcie pracy.",
                    ExpectedVersion = 1
                });
        }

        using var response = await _client.SendAsync(request);

        Assert.Equal(
            HttpStatusCode.Unauthorized,
            response.StatusCode);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Push_IsSentOnlyForActiveSession(
    bool logoutBeforeProcessing)
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Owner.Auth.AccessToken);

        var registerResponse = await _client.PutAsJsonAsync(
            "/api/push-devices",
            new RegisterPushDeviceRequest
            {
                FirebaseInstallationId =
                    $"test-installation-{Guid.NewGuid():N}"
            });

        Assert.Equal(HttpStatusCode.OK, registerResponse.StatusCode);

        if (logoutBeforeProcessing)
        {
            var logoutResponse = await _client.PostAsync(
                "/api/auth/logout",
                content: null);

            logoutResponse.EnsureSuccessStatusCode();
        }

        UseToken(scenario.Resident.Auth.AccessToken);

        var commentResponse = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new CreateTicketCommentRequest
            {
                Content = "Aktualizacja zgłoszenia do testu push."
            });

        Assert.Equal(
            HttpStatusCode.Created,
            commentResponse.StatusCode);

        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var queued = await db.NotificationPushMessages
            .AsNoTracking()
            .SingleAsync(message =>
                message.Notification.TicketId == ticket.Id &&
                message.Notification.RecipientUserId ==
                    scenario.Owner.UserId);

        var sender = new RecordingPushSender();

        var processor = new PushOutboxProcessor(db, sender);

        var processed = await processor.ProcessAsync(
            queued.Id,
            CancellationToken.None);

        Assert.True(processed);

        var saved = await db.NotificationPushMessages
            .AsNoTracking()
            .SingleAsync(message => message.Id == queued.Id);

        Assert.NotNull(saved.ProcessedAtUtc);

        if (logoutBeforeProcessing)
        {
            Assert.Empty(sender.SentNotifications);
            Assert.Equal("NoActiveDevices", saved.CompletionReason);
        }
        else
        {
            Assert.Single(sender.SentNotifications);
            Assert.Equal("AcceptedByFcm", saved.CompletionReason);
        }
    }

    [Fact]
    public async Task CreateOwnedOrganization_RequiresAuthentication()
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var response = await _client.PostAsJsonAsync(
            "/api/me/organizations",
            new CreateOwnedOrganizationRequest { Name = "Organizacja bez logowania" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task CreateOwnedOrganization_AddsOwnerMembership_WithoutChangingOtherRoles()
    {
        var scenario = await CreateTicketScenarioAsync();
        UseToken(scenario.Resident.Auth.AccessToken);

        var beforeResponse = await _client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, beforeResponse.StatusCode);
        var before = await ReadAsync<CurrentUserResponse>(beforeResponse);

        var response = await _client.PostAsJsonAsync(
            "/api/me/organizations",
            new CreateOwnedOrganizationRequest { Name = "  Nowa własna organizacja  " });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<CreatedOrganizationResponse>(response);
        Assert.NotEqual(Guid.Empty, created.OrganizationId);
        Assert.Equal("Nowa własna organizacja", created.OrganizationName);

        var afterResponse = await _client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, afterResponse.StatusCode);
        var after = await ReadAsync<CurrentUserResponse>(afterResponse);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.Organizations.Count + 1, after.Organizations.Count);
        Assert.Contains(after.Organizations, item =>
            item.OrganizationId == created.OrganizationId && item.Role == "Owner");

        foreach (var existing in before.Organizations)
        {
            Assert.Contains(after.Organizations, item =>
                item.OrganizationId == existing.OrganizationId && item.Role == existing.Role);
        }

        var buildingsResponse = await _client.GetAsync(
            $"/api/organizations/{created.OrganizationId:D}/buildings");
        Assert.Equal(HttpStatusCode.OK, buildingsResponse.StatusCode);
        var buildings = await ReadAsync<PagedResponse<BuildingResponse>>(buildingsResponse);
        Assert.Empty(buildings.Items);
        Assert.Equal(0, buildings.TotalCount);
    }

    [Fact]
    public async Task CreateOwnedOrganization_DoesNotGrantAccessToAnotherUser()
    {
        var first = await CreateTicketScenarioAsync();
        var other = await CreateTicketScenarioAsync();
        UseToken(first.Resident.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            "/api/me/organizations",
            new CreateOwnedOrganizationRequest { Name = "Prywatna organizacja" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await ReadAsync<CreatedOrganizationResponse>(response);

        UseToken(other.Resident.Auth.AccessToken);
        var forbidden = await _client.GetAsync(
            $"/api/organizations/{created.OrganizationId:D}/buildings");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var profileResponse = await _client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
        var profile = await ReadAsync<CurrentUserResponse>(profileResponse);
        Assert.DoesNotContain(profile.Organizations,
            item => item.OrganizationId == created.OrganizationId);
    }
    [Fact]
    public async Task TicketAssignees_RequireAuthentication()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        using var response = await _client.GetAsync(
            $"/api/organizations/{Guid.NewGuid():D}/ticket-assignees");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TicketAssignees_OwnerGetsEmptyPage_NotOwnerAsTechnician()
    {
        var owner = await CreateOwnerForAssigneeTestsAsync();
        UseToken(owner.Auth.AccessToken);
        using var response = await _client.GetAsync(
            $"/api/organizations/{owner.OrganizationId:D}/ticket-assignees?Page=1&PageSize=10");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await ReadAsync<PagedResponse<TicketAssigneeOptionResponse>>(response);
        Assert.Equal(0, page.TotalCount);
        Assert.Empty(page.Items);
        Assert.Equal(1, page.Page);
        Assert.Equal(10, page.PageSize);
    }

    [Fact]
    public async Task TicketAssignees_AnotherOwnerCannotReadOrganization()
    {
        var ownerA = await CreateOwnerForAssigneeTestsAsync();
        var ownerB = await CreateOwnerForAssigneeTestsAsync();
        UseToken(ownerB.Auth.AccessToken);
        using var response = await _client.GetAsync(
            $"/api/organizations/{ownerA.OrganizationId:D}/ticket-assignees");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("Page=0")]
    [InlineData("PageSize=101")]
    [InlineData("UserId=00000000-0000-0000-0000-000000000000")]
    public async Task TicketAssignees_RejectInvalidQuery(string query)
    {
        var owner = await CreateOwnerForAssigneeTestsAsync();
        UseToken(owner.Auth.AccessToken);
        using var response = await _client.GetAsync(
            $"/api/organizations/{owner.OrganizationId:D}/ticket-assignees?{query}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<(Guid OrganizationId, AuthResponse Auth)> CreateOwnerForAssigneeTestsAsync()
    {
        _client.DefaultRequestHeaders.Authorization = null;
        var email = $"assignees-{Guid.NewGuid():N}@example.test";
        const string password = "TestPassword123!";
        using var registration = await _client.PostAsJsonAsync("/api/auth/register-owner",
            new RegisterOwnerRequest
            {
                FirstName = "Anna",
                LastName = "Testowa",
                Email = email,
                Password = password,
                OrganizationName = "Test wyboru serwisanta"
            });
        Assert.Equal(HttpStatusCode.Created, registration.StatusCode);
        var created = await ReadAsync<RegisterOwnerResponse>(registration);
        using var login = await _client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest { Email = email, Password = password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auth = await ReadAsync<AuthResponse>(login);
        return (created.OrganizationId, auth);
    }


    private async Task<TestOwner> RegisterAndLoginAsync()
    {
        _client.DefaultRequestHeaders.Authorization = null;

        var email = $"test-{Guid.NewGuid():N}@example.com";

        var registration = await _client.PostAsJsonAsync(
            "/api/auth/register-owner",
            new RegisterOwnerRequest
            {
                FirstName = "Test",
                LastName = "Integracyjny",
                Email = email,
                Password = TestPassword,
                OrganizationName = $"Organizacja {Guid.NewGuid():N}"
            });

        Assert.Equal(
            HttpStatusCode.Created,
            registration.StatusCode);

        var account = await ReadAsync<RegisterOwnerResponse>(
            registration);

        var login = await _client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest
            {
                Email = email,
                Password = TestPassword
            });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var auth = await ReadAsync<AuthResponse>(login);

        return new TestOwner(
            account.UserId,
            account.OrganizationId,
            email,
            auth);
    }

    private async Task<BuildingResponse> CreateBuildingAsync(
        TestOwner owner)
    {
        UseToken(owner.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            BuildingsUrl(owner.OrganizationId),
            BuildingRequest());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        return await ReadAsync<BuildingResponse>(response);
    }

    private async Task ChangeMembershipAsync(
        TestOwner owner,
        OrganizationRole role,
        bool isActive)
    {
        using var scope = _factory.Services.CreateScope();

        var db = scope.ServiceProvider
            .GetRequiredService<AppDbContext>();

        var membership = await db.OrganizationMemberships
            .SingleAsync(membership =>
                membership.OrganizationId == owner.OrganizationId &&
                membership.UserId == owner.UserId);

        membership.Role = role;
        membership.IsActive = isActive;

        await db.SaveChangesAsync();
    }

    private void UseToken(string token)
    {
        _client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
    }

    private static string BuildingsUrl(Guid organizationId)
    {
        return $"/api/organizations/{organizationId}/buildings";
    }

    private static CreateBuildingRequest BuildingRequest()
    {
        return new CreateBuildingRequest
        {
            Name = "Budynek testowy",
            City = "Bydgoszcz",
            PostalCode = "85-888",
            Street = "Testowa",
            BuildingNumber = "1"
        };
    }

    private static async Task<T> ReadAsync<T>(
        HttpResponseMessage response)
        where T : class
    {
        var result = await response.Content.ReadFromJsonAsync<T>();

        Assert.NotNull(result);

        return result!;
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    private sealed record TestOwner(
        Guid UserId,
        Guid OrganizationId,
        string Email,
        AuthResponse Auth);
}

