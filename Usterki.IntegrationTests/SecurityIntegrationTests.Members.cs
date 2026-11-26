using System;
using System.Collections.Generic;
using System.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Usterki.Contracts.Common;
using Usterki.Contracts.Members;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;
using Usterki.Domain.Entities;
using Usterki.Infrastructure.Persistence;
using Xunit;

namespace Usterki.IntegrationTests;

public partial class SecurityIntegrationTests
{
    [Fact]
    public async Task SuspendedResident_LosesAccess_WithExistingToken()
    {
        var scenario = await CreateTicketScenarioAsync();

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Owner.Auth.AccessToken);

        var comment = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new { Content = "Sprawdzimy zgłoszoną usterkę." });

        Assert.Equal(HttpStatusCode.Created, comment.StatusCode);

        UseToken(scenario.Resident.Auth.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            (await _client.GetAsync(
                $"/api/tickets/{ticket.Id}/photos")).StatusCode);

        var before = await _client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        var beforeJson =
            await before.Content.ReadFromJsonAsync<JsonElement>();

        Assert.True(beforeJson.GetProperty("totalCount").GetInt32() > 0);

        var suspended = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            false);

        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        var suspension =
            await ReadAsync<MemberAccessChangeResponse>(suspended);

        Assert.True(suspension.Changed);
        Assert.False(suspension.IsActive);

        var repeated = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            false);

        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);

        Assert.False(
            (await ReadAsync<MemberAccessChangeResponse>(repeated))
            .Changed);


        var memberList = await _client.GetAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}/members" +
            "?Role=Resident&IsActive=false&Page=1&PageSize=1");

        Assert.Equal(HttpStatusCode.OK, memberList.StatusCode);

        var members = await ReadAsync<
            PagedResponse<OrganizationMemberResponse>>(memberList);

        Assert.Equal(1, members.TotalCount);
        Assert.Equal(
            scenario.Resident.UserId,
            Assert.Single(members.Items).UserId);


        UseToken(scenario.Resident.Auth.AccessToken);

        foreach (var path in new[]
        {
            $"/api/tickets/{ticket.Id}",
            $"/api/tickets/{ticket.Id}/comments",
            $"/api/tickets/{ticket.Id}/photos",
            $"/api/tickets/{ticket.Id}/status-history"
        })
        {
            Assert.Equal(
                HttpStatusCode.NotFound,
                (await _client.GetAsync(path)).StatusCode);
        }

        var forbiddenComment = await _client.PostAsJsonAsync(
            $"/api/tickets/{ticket.Id}/comments",
            new { Content = "Komentarz po utracie dostępu." });

        Assert.Equal(
            HttpStatusCode.NotFound,
            forbiddenComment.StatusCode);

        var notifications = await _client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, notifications.StatusCode);

        var notificationsJson =
            await notifications.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(
            0,
            notificationsJson.GetProperty("totalCount").GetInt32());

        var mine = await _client.GetAsync("/api/tickets/mine");
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);

        var minePage =
            await ReadAsync<PagedResponse<TicketResponse>>(mine);

        Assert.Empty(minePage.Items);

        var otherOrganization = await _client.GetAsync(
            $"/api/organizations/{scenario.Resident.OrganizationId}/tickets");

        Assert.Equal(HttpStatusCode.OK, otherOrganization.StatusCode);

        var restored = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            true);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        UseToken(scenario.Resident.Auth.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            (await _client.GetAsync(
                $"/api/tickets/{ticket.Id}")).StatusCode);

        UseToken(scenario.Owner.Auth.AccessToken);

        var history = await _client.GetAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/members/access-history?userId={scenario.Resident.UserId}");

        Assert.Equal(HttpStatusCode.OK, history.StatusCode);

        var historyPage = await ReadAsync<
            PagedResponse<OrganizationAccessAuditResponse>>(history);

        Assert.Equal(2, historyPage.TotalCount);
    }

    [Fact]
    public async Task SuspendedTechnician_IsUnassigned_AndAssignmentsDoNotReturn()
    {
        var scenario = await CreateTicketScenarioAsync();
        var technician = await RegisterAndLoginAsync();

        await AddTechnicianAsync(scenario.Owner, technician);

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        UseToken(scenario.Owner.Auth.AccessToken);

        var assignment = await _client.PutAsJsonAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment",
            new
            {
                TechnicianId = technician.UserId,
                ExpectedVersion = ticket.Version,
                Reason = "Przydział do obsługi zgłoszenia."
            });

        Assert.Equal(HttpStatusCode.OK, assignment.StatusCode);

        var assigned = await ReadAsync<TicketResponse>(assignment);

        UseToken(technician.Auth.AccessToken);

        Assert.Equal(
            HttpStatusCode.OK,
            (await _client.GetAsync(
                $"/api/tickets/{ticket.Id}")).StatusCode);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await _client.GetAsync(
                $"/api/organizations/{scenario.Owner.OrganizationId}/members"))
            .StatusCode);

        var suspended = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            technician.UserId,
            false);

        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        var result =
            await ReadAsync<MemberAccessChangeResponse>(suspended);

        Assert.Equal(1, result.UnassignedTickets);

        var currentResponse = await _client.GetAsync(
            $"/api/tickets/{ticket.Id}");

        Assert.Equal(HttpStatusCode.OK, currentResponse.StatusCode);

        var current = await ReadAsync<TicketResponse>(currentResponse);

        Assert.Null(current.AssignedTechnicianId);
        Assert.Equal(assigned.Version + 1, current.Version);

        var restored = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            technician.UserId,
            true);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        UseToken(technician.Auth.AccessToken);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await _client.GetAsync(
                $"/api/tickets/{ticket.Id}")).StatusCode);

        var assignedResponse =
            await _client.GetAsync("/api/tickets/assigned");

        Assert.Equal(HttpStatusCode.OK, assignedResponse.StatusCode);

        var assignedPage =
            await ReadAsync<PagedResponse<TicketResponse>>(assignedResponse);

        Assert.Empty(assignedPage.Items);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var unassignmentCount = await db
            .Set<TicketAssignmentHistory>()
            .CountAsync(x =>
                x.TicketId == ticket.Id &&
                x.PreviousTechnicianId == technician.UserId &&
                x.NewTechnicianId == null);

        Assert.Equal(1, unassignmentCount);
    }

    [Fact]
    public async Task Manager_HasLimitedPermissions_AndInvitationsStayRevoked()
    {
        var scenario = await CreateTicketScenarioAsync();
        var manager = await RegisterAndLoginAsync();
        var otherManager = await RegisterAndLoginAsync();

        await AddManagerMemberAsync(scenario.Owner, manager);
        await AddManagerMemberAsync(scenario.Owner, otherManager);

        UseToken(scenario.Resident.Auth.AccessToken);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await _client.GetAsync(
                $"/api/organizations/{scenario.Owner.OrganizationId}/members"))
            .StatusCode);

        foreach (var protectedUserId in new[]
        {
            scenario.Owner.UserId,
            manager.UserId,
            otherManager.UserId
        })
        {
            var denied = await SetMemberAccessAsync(
                manager,
                scenario.Owner.OrganizationId,
                protectedUserId,
                false);

            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        var allowed = await SetMemberAccessAsync(
            manager,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            false);

        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

        var restoreResident = await SetMemberAccessAsync(
            manager,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            true);

        Assert.Equal(HttpStatusCode.OK, restoreResident.StatusCode);

        UseToken(manager.Auth.AccessToken);

        var addManagerDenied = await _client.PostAsJsonAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}/members/managers",
            new AddManagerRequest
            {
                Email = scenario.Resident.Email,
                Reason = "Próba nadania uprawnień."
            });

        Assert.Equal(
            HttpStatusCode.Forbidden,
            addManagerDenied.StatusCode);

        var invitationId = Guid.NewGuid();
        var email = $"invitation-{Guid.NewGuid():N}@example.test";

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            db.Set<ResidentInvitation>().Add(new ResidentInvitation
            {
                Id = invitationId,
                UnitId = scenario.Unit.Id,
                CreatedByUserId = manager.UserId,
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                TokenHash = Convert.ToHexString(
                    RandomNumberGenerator.GetBytes(32)),
                CreatedAtUtc = DateTime.UtcNow,
                ExpiresAtUtc = DateTime.UtcNow.AddDays(7)
            });

            await db.SaveChangesAsync();
        }

        var suspended = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            manager.UserId,
            false);

        Assert.Equal(HttpStatusCode.OK, suspended.StatusCode);

        Assert.Equal(
            1,
            (await ReadAsync<MemberAccessChangeResponse>(suspended))
            .RevokedInvitations);

        var restored = await SetMemberAccessAsync(
            scenario.Owner,
            scenario.Owner.OrganizationId,
            manager.UserId,
            true);

        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider
                .GetRequiredService<AppDbContext>();

            var invitation = await db.Set<ResidentInvitation>()
                .AsNoTracking()
                .SingleAsync(x => x.Id == invitationId);

            Assert.NotNull(invitation.RevokedAtUtc);
            Assert.Null(invitation.AcceptedAtUtc);
        }
    }

    [Fact]
    public async Task ForeignOwner_CannotManageOrganizationMembers()
    {
        var scenario = await CreateTicketScenarioAsync();
        var foreignOwner = await RegisterAndLoginAsync();

        var change = await SetMemberAccessAsync(
            foreignOwner,
            scenario.Owner.OrganizationId,
            scenario.Resident.UserId,
            false);

        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);

        foreach (var suffix in new[] { "", "/access-history" })
        {
            var response = await _client.GetAsync(
                $"/api/organizations/{scenario.Owner.OrganizationId}" +
                $"/members{suffix}");

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.True(await db.OrganizationMemberships.AnyAsync(x =>
            x.OrganizationId == scenario.Owner.OrganizationId &&
            x.UserId == scenario.Resident.UserId &&
            x.IsActive));
    }

    [Fact]
    public async Task ChangeMemberAccess_RequiresExplicitIsActive()
    {
        var scenario = await CreateTicketScenarioAsync();

        UseToken(scenario.Owner.Auth.AccessToken);

        var response = await _client.PutAsJsonAsync(
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/members/{scenario.Resident.UserId}/access",
            new { Reason = "Brak jawnego stanu w żądaniu." });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.True(await db.OrganizationMemberships.AnyAsync(x =>
            x.OrganizationId == scenario.Owner.OrganizationId &&
            x.UserId == scenario.Resident.UserId &&
            x.IsActive));

        Assert.False(await db.OrganizationAccessAudits.AnyAsync(x =>
            x.OrganizationId == scenario.Owner.OrganizationId));
    }

    [Fact]
    public async Task ConcurrentAssignmentAndSuspension_DoNotLeaveInactiveAssignee()
    {
        var scenario = await CreateTicketScenarioAsync();
        var technician = await RegisterAndLoginAsync();

        await AddTechnicianAsync(scenario.Owner, technician);

        var ticket = await CreateTicketForAsync(
            scenario.Resident,
            scenario.Unit.Id);

        using var assignmentRequest = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/tickets/{ticket.Id}/assignment");

        assignmentRequest.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                scenario.Owner.Auth.AccessToken);

        assignmentRequest.Content = JsonContent.Create(new
        {
            TechnicianId = technician.UserId,
            ExpectedVersion = ticket.Version,
            Reason = "Równoczesny przydział."
        });

        using var suspensionRequest = new HttpRequestMessage(
            HttpMethod.Put,
            $"/api/organizations/{scenario.Owner.OrganizationId}" +
            $"/members/{technician.UserId}/access");

        suspensionRequest.Headers.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                scenario.Owner.Auth.AccessToken);

        suspensionRequest.Content = JsonContent.Create(
            new ChangeMemberAccessRequest
            {
                IsActive = false,
                Reason = "Równoczesne zawieszenie dostępu."
            });


        var responses = await Task.WhenAll(
            _client.SendAsync(assignmentRequest),
            _client.SendAsync(suspensionRequest));

        using var assignmentResponse = responses[0];
        using var suspensionResponse = responses[1];

        Assert.Equal(
            HttpStatusCode.OK,
            suspensionResponse.StatusCode);


        Assert.True(
            assignmentResponse.StatusCode is
                HttpStatusCode.OK or
                HttpStatusCode.BadRequest or
                HttpStatusCode.NotFound or
                HttpStatusCode.Conflict);

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var currentTicket = await db.Tickets
            .AsNoTracking()
            .SingleAsync(x => x.Id == ticket.Id);

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .SingleAsync(x =>
                x.OrganizationId == scenario.Owner.OrganizationId &&
                x.UserId == technician.UserId);

        Assert.False(membership.IsActive);
        Assert.Null(currentTicket.AssignedTechnicianId);
    }

    private async Task AddManagerMemberAsync(
        TestOwner owner,
        TestOwner manager)
    {
        UseToken(owner.Auth.AccessToken);

        var response = await _client.PostAsJsonAsync(
            $"/api/organizations/{owner.OrganizationId}/members/managers",
            new AddManagerRequest
            {
                Email = manager.Email,
                Reason = "Dodanie menedżera w teście."
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private Task<HttpResponseMessage> SetMemberAccessAsync(
        TestOwner actor,
        Guid organizationId,
        Guid userId,
        bool isActive)
    {
        UseToken(actor.Auth.AccessToken);

        return _client.PutAsJsonAsync(
            $"/api/organizations/{organizationId}/members/{userId}/access",
            new ChangeMemberAccessRequest
            {
                IsActive = isActive,
                Reason = isActive
                    ? "Przywrócenie dostępu w teście."
                    : "Zawieszenie dostępu w teście."
            });
    }
}