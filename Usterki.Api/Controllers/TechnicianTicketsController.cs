using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Usterki.Api.Errors;
using Usterki.Contracts.Tickets;
using Usterki.Domain.Entities;
using Usterki.Domain.Enums;
using Usterki.Domain.Rules;
using Usterki.Infrastructure.Access;
using Usterki.Infrastructure.Notifications;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Controllers;

[ApiController]
[Route("api/technician/tickets")]
[Authorize]
public sealed class TechnicianTicketsController : ControllerBase
{
    private readonly AppDbContext _db;

    public TechnicianTicketsController(AppDbContext db)
    {
        _db = db;
    }

    [HttpGet("{ticketId:guid}")]
    public async Task<ActionResult<TechnicianTicketDetailsResponse>>
        GetById(
            Guid ticketId,
            CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        Response.Headers["Cache-Control"] = "no-store";

        var ticket = await AccessibleTickets(userId)
            .Where(ticket => ticket.Id == ticketId)
            .Include(ticket => ticket.Unit)
                .ThenInclude(unit => unit.Building)
            .SingleOrDefaultAsync(cancellationToken);

        if (ticket is null)
        {
            return NotFound();
        }

        return Ok(ToDetails(ticket));
    }

    [HttpPatch("{ticketId:guid}/status")]
    public async Task<ActionResult<TechnicianTicketDetailsResponse>>
        ChangeStatus(
            Guid ticketId,
            ChangeTicketStatusRequest request,
            [FromServices] TicketNotificationService notifications,
            CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
        {
            return Unauthorized();
        }

        Response.Headers["Cache-Control"] = "no-store";

        if (!Enum.TryParse<TicketStatus>(
                request.Status,
                ignoreCase: false,
                out var targetStatus) ||
            !Enum.IsDefined(typeof(TicketStatus), targetStatus) ||
            targetStatus.ToString() != request.Status)
        {
            return BadRequest(ApiErrors.Create(
                HttpContext,
                StatusCodes.Status400BadRequest,
                code: "invalid_ticket_status",
                detail: "Nieprawidłowy status zgłoszenia."));
        }

        //odczytanie organizacji do której jest dostęp serwisanta
        
        var organizationId = await AccessibleTickets(userId)
            .Where(ticket => ticket.Id == ticketId)
            .Select(ticket =>
                (Guid?)ticket.Unit.Building.OrganizationId)
            .SingleOrDefaultAsync(cancellationToken);

        if (organizationId is null)
        {
            return NotFound();
        }

        await using var transaction =
            await OrganizationWriteLock.BeginAsync(
                _db,
                organizationId.Value,
                cancellationToken);

        //sprawdzenie uprawnień
        var ticket = await AccessibleTickets(userId)
            .AsTracking()
            .Where(ticket =>
                ticket.Id == ticketId &&
                ticket.Unit.Building.OrganizationId ==
                    organizationId.Value)
            .Include(ticket => ticket.Unit)
                .ThenInclude(unit => unit.Building)
            .SingleOrDefaultAsync(cancellationToken);

        if (ticket is null)
        {
            return NotFound();
        }

        if (ticket.Version != request.ExpectedVersion)
        {
            return TicketVersionConflict();
        }

        if (!TechnicianTicketStatusRules.CanChange(
                ticket.Status,
                targetStatus))
        {
            return BadRequest(ApiErrors.Create(
                HttpContext,
                StatusCodes.Status400BadRequest,
                code: "ticket_status_change_not_allowed",
                detail:
                    "Ta zmiana statusu nie jest dostępna " +
                    "dla serwisanta."));
        }

        var previousStatus = ticket.Status;

        ticket.Status = targetStatus;
        ticket.Version++;

        _db.TicketStatusHistories.Add(new TicketStatusHistory
        {
            TicketId = ticket.Id,
            FromStatus = previousStatus,
            ToStatus = targetStatus,
            ChangedByUserId = userId,
            Reason = request.Reason.Trim(),
            ChangedAtUtc = DateTime.UtcNow
        });

        try
        {
            await notifications.StageAsync(
                ticket,
                userId,
                NotificationType.StatusChanged,
                cancellationToken);

            await _db.SaveChangesAsync(cancellationToken);

            var response = ToDetails(ticket);

            await transaction.CommitAsync(cancellationToken);

            return Ok(response);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(
                CancellationToken.None);

            return TicketVersionConflict();
        }
    }

    private IQueryable<Ticket> AccessibleTickets(Guid userId)
    {
        return _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.AssignedTechnicianId == userId &&
                _db.Users.Any(user =>
                    user.Id == userId &&
                    user.IsActive) &&
                _db.OrganizationMemberships.Any(membership =>
                    membership.UserId == userId &&
                    membership.OrganizationId ==
                        ticket.Unit.Building.OrganizationId &&
                    membership.IsActive &&
                    membership.Role == OrganizationRole.Technician));
    }

    private static TechnicianTicketDetailsResponse ToDetails(
        Ticket ticket)
    {
        var unit = ticket.Unit;
        var building = unit.Building;

        var response = new TicketResponse(
            ticket.Id,
            building.OrganizationId,
            unit.BuildingId,
            ticket.UnitId,
            unit.Number,
            ticket.ReporterId,
            ticket.Title,
            ticket.Description,
            ticket.LocationDetails,
            ticket.Category.ToString(),
            ticket.Status.ToString(),
            ticket.CreatedAtUtc,
            ticket.Version,
            ticket.AssignedTechnicianId);

        var allowedStatuses =
            TechnicianTicketStatusRules
                .GetAllowedTargets(ticket.Status)
                .Select(status => status.ToString())
                .ToArray();

        return new TechnicianTicketDetailsResponse(
            response,
            building.Name,
            building.City,
            building.PostalCode,
            building.Street,
            building.BuildingNumber,
            unit.Floor,
            allowedStatuses);
    }

    private ConflictObjectResult TicketVersionConflict()
    {
        return Conflict(ApiErrors.Create(
            HttpContext,
            StatusCodes.Status409Conflict,
            code: "ticket_version_conflict",
            detail:
                "Zgłoszenie zostało zmienione. " +
                "Pobierz aktualne dane i ponów operację."));
    }

    private bool TryGetUserId(out Guid userId)
    {
        var subject = User.FindFirst(
            JwtRegisteredClaimNames.Sub)?.Value;

        return Guid.TryParse(subject, out userId);
    }
}