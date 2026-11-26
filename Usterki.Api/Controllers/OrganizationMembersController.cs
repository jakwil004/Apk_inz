using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Usterki.Api.Errors;
using Usterki.Contracts.Common;
using Usterki.Contracts.Members;
using Usterki.Contracts.Properties;
using Usterki.Domain.Entities;
using Usterki.Domain.Enums;
using Usterki.Infrastructure.Access;
using Usterki.Infrastructure.Identity;
using Usterki.Infrastructure.Notifications;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/organizations/{organizationId:guid}/members")]
public sealed class OrganizationMembersController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly TicketNotificationService _notifications;

    public OrganizationMembersController(
        AppDbContext db,
        UserManager<ApplicationUser> users,
        TicketNotificationService notifications)
    {
        _db = db;
        _users = users;
        _notifications = notifications;
    }

    [HttpGet]
    public async Task<ActionResult<
        PagedResponse<OrganizationMemberResponse>>> GetMembers(
        Guid organizationId,
        [FromQuery] MemberListQuery filters,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var actorRole = await GetActorRoleAsync(
            organizationId,
            actorId,
            cancellationToken);

        if (!CanManage(actorRole))
            return Forbid();

        var query =
            from membership in _db.OrganizationMemberships.AsNoTracking()
            join user in _db.Users.AsNoTracking()
                on membership.UserId equals user.Id
            where membership.OrganizationId == organizationId
            select new { Membership = membership, User = user };

        if (filters.IsActive is bool isActive)
        {
            query = query.Where(
                x => x.Membership.IsActive == isActive);
        }

        if (!string.IsNullOrEmpty(filters.Role))
        {
            var role = Enum.Parse<OrganizationRole>(filters.Role);

            query = query.Where(
                x => x.Membership.Role == role);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(x => x.User.LastName)
            .ThenBy(x => x.User.FirstName)
            .ThenBy(x => x.User.Id)
            .Skip((filters.Page - 1) * filters.PageSize)
            .Take(filters.PageSize)
            .Select(x => new OrganizationMemberResponse(
                x.User.Id,
                x.User.Email ?? string.Empty,
                x.User.FirstName,
                x.User.LastName,
                x.Membership.Role.ToString(),
                x.Membership.IsActive,
                x.User.IsActive,
                x.Membership.JoinedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResponse<OrganizationMemberResponse>(
            items,
            filters.Page,
            filters.PageSize,
            totalCount));
    }

    [HttpPost("managers")]
    public async Task<ActionResult<OrganizationMemberResponse>> AddManager(
        Guid organizationId,
        AddManagerRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        if (await GetActorRoleAsync(
                organizationId,
                actorId,
                cancellationToken) != OrganizationRole.Owner)
        {
            return Forbid();
        }

        var reason = request.Reason.Trim();

        if (reason.Length < 3)
        {
            ModelState.AddModelError(
                nameof(request.Reason),
                "Podaj powód o długości co najmniej 3 znaków.");

            return ValidationProblem(ModelState);
        }

        await using var transaction =
            await OrganizationWriteLock.BeginAsync(
                _db,
                organizationId,
                cancellationToken);

        //powtórzenie sprawdzenia
        if (await GetActorRoleAsync(
                organizationId,
                actorId,
                cancellationToken) != OrganizationRole.Owner)
        {
            return Forbid();
        }

        var normalizedEmail = _users.NormalizeEmail(request.Email.Trim());

        var user = await _db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.NormalizedEmail == normalizedEmail && x.IsActive,
                cancellationToken);

        if (user is null)
        {
            return Failure(
                StatusCodes.Status404NotFound,
                "active_user_not_found",
                "Nie znaleziono aktywnego konta o podanym adresie e-mail.");
        }

        var membershipExists = await _db.OrganizationMemberships
            .AnyAsync(
                x => x.OrganizationId == organizationId &&
                     x.UserId == user.Id,
                cancellationToken);

        if (membershipExists)
        {
            return Failure(
                StatusCodes.Status409Conflict,
                "membership_exists",
                "Użytkownik ma już członkostwo w tej organizacji.");
        }

        var now = DateTime.UtcNow;

        _db.OrganizationMemberships.Add(new OrganizationMembership
        {
            OrganizationId = organizationId,
            UserId = user.Id,
            Role = OrganizationRole.Manager,
            IsActive = true,
            JoinedAtUtc = now
        });

        _db.OrganizationAccessAudits.Add(new OrganizationAccessAudit
        {
            OrganizationId = organizationId,
            TargetUserId = user.Id,
            ChangedByUserId = actorId,
            Role = OrganizationRole.Manager,
            PreviousIsActive = null,
            IsActive = true,
            Reason = reason,
            ChangedAtUtc = now
        });

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation
            })
        {
            await transaction.RollbackAsync(CancellationToken.None);

            return Failure(
                StatusCodes.Status409Conflict,
                "membership_creation_conflict",
                "Nie udało się utworzyć członkostwa. Odśwież listę członków.");
        }

        return StatusCode(
            StatusCodes.Status201Created,
            new OrganizationMemberResponse(
                user.Id,
                user.Email ?? string.Empty,
                user.FirstName,
                user.LastName,
                OrganizationRole.Manager.ToString(),
                true,
                user.IsActive,
                now));
    }

    [HttpPut("{memberUserId:guid}/access")]
    public async Task<ActionResult<MemberAccessChangeResponse>> ChangeAccess(
        Guid organizationId,
        Guid memberUserId,
        ChangeMemberAccessRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var actorRole = await GetActorRoleAsync(
            organizationId,
            actorId,
            cancellationToken);

        if (!CanManage(actorRole))
            return Forbid();

        var reason = request.Reason.Trim();

        if (reason.Length < 3)
        {
            ModelState.AddModelError(
                nameof(request.Reason),
                "Podaj powód o długości co najmniej 3 znaków.");

            return ValidationProblem(ModelState);
        }

        //odrzcuenie braku wartości aby uniknąć błedów w dalszej części kodu
        var isActive = request.IsActive!.Value;

        await using var transaction =
            await OrganizationWriteLock.BeginAsync(
                _db,
                organizationId,
                cancellationToken);

        actorRole = await GetActorRoleAsync(
            organizationId,
            actorId,
            cancellationToken);

        if (!CanManage(actorRole))
            return Forbid();

        var membership = await _db.OrganizationMemberships
            .SingleOrDefaultAsync(
                x => x.OrganizationId == organizationId &&
                     x.UserId == memberUserId,
                cancellationToken);

        if (membership is null)
            return NotFound();

        if (memberUserId == actorId ||
            membership.Role == OrganizationRole.Owner)
        {
            return Forbid();
        }

        if (actorRole == OrganizationRole.Manager &&
            membership.Role is not (
                OrganizationRole.Resident or
                OrganizationRole.Technician))
        {
            return Forbid();
        }

        if (isActive)
        {
            var accountIsActive = await _db.Users.AnyAsync(
                x => x.Id == memberUserId && x.IsActive,
                cancellationToken);

            if (!accountIsActive)
            {
                return Failure(
                    StatusCodes.Status409Conflict,
                    "account_inactive",
                    "Nie można przywrócić dostępu nieaktywnemu kontu.");
            }
        }

        if (membership.IsActive == isActive)
        {
            return Ok(new MemberAccessChangeResponse(
                memberUserId,
                isActive,
                false,
                0,
                0));
        }

        var previousIsActive = membership.IsActive;
        var now = DateTime.UtcNow;

        membership.IsActive = isActive;

        List<Ticket> unassignedTickets = [];
        var revokedInvitations = 0;

        try
        {
            if (!isActive)
            {
                //obejmowanie odrzuconych zgłoszeń
                unassignedTickets = await _db.Tickets
                    .Where(ticket =>
                        ticket.Unit.Building.OrganizationId == organizationId &&
                        ticket.AssignedTechnicianId == memberUserId)
                    .OrderBy(ticket => ticket.Id)
                    .ToListAsync(cancellationToken);

                foreach (var ticket in unassignedTickets)
                {
                    ticket.AssignedTechnicianId = null;
                    ticket.Version++;

                    _db.Set<TicketAssignmentHistory>().Add(
                        new TicketAssignmentHistory
                        {
                            Id = Guid.NewGuid(),
                            TicketId = ticket.Id,
                            PreviousTechnicianId = memberUserId,
                            NewTechnicianId = null,
                            ChangedByUserId = actorId,
                            Reason = reason,
                            ChangedAtUtc = now
                        });
                }

                revokedInvitations = await _db
                    .Set<ResidentInvitation>()
                    .Where(invitation =>
                        invitation.Unit.Building.OrganizationId == organizationId &&
                        invitation.CreatedByUserId == memberUserId &&
                        invitation.AcceptedAtUtc == null &&
                        invitation.RevokedAtUtc == null &&
                        invitation.ExpiresAtUtc > now)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(
                            invitation => invitation.RevokedAtUtc,
                            (DateTime?)now),
                        cancellationToken);
            }

            _db.OrganizationAccessAudits.Add(
                new OrganizationAccessAudit
                {
                    OrganizationId = organizationId,
                    TargetUserId = memberUserId,
                    ChangedByUserId = actorId,
                    Role = membership.Role,
                    PreviousIsActive = previousIsActive,
                    IsActive = isActive,
                    Reason = reason,
                    UnassignedTickets = unassignedTickets.Count,
                    RevokedInvitations = revokedInvitations,
                    ChangedAtUtc = now
                });

            await _db.SaveChangesAsync(cancellationToken);
            //zapytania usługi widzą już nieaktywne członkostwo
         
            foreach (var ticket in unassignedTickets)
            {
                await _notifications.StageAsync(
                    ticket,
                    actorId,
                    NotificationType.AssignmentChanged,
                    cancellationToken);
            }

            if (unassignedTickets.Count > 0)
            {
                await _db.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(CancellationToken.None);

            return Failure(
                StatusCodes.Status409Conflict,
                "membership_change_conflict",
                "Zgłoszenie zmieniło się podczas operacji. " +
                "Nie zapisano zmiany dostępu. Ponów operację.");
        }

        return Ok(new MemberAccessChangeResponse(
            memberUserId,
            isActive,
            true,
            unassignedTickets.Count,
            revokedInvitations));
    }

    [HttpGet("access-history")]
    public async Task<ActionResult<
        PagedResponse<OrganizationAccessAuditResponse>>> GetAccessHistory(
        Guid organizationId,
        [FromQuery] PaginationQuery pagination,
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var actorId))
            return Unauthorized();

        var actorRole = await GetActorRoleAsync(
            organizationId,
            actorId,
            cancellationToken);

        if (!CanManage(actorRole))
            return Forbid();

        var query = _db.OrganizationAccessAudits
            .AsNoTracking()
            .Where(x => x.OrganizationId == organizationId);

        if (userId.HasValue)
        {
            query = query.Where(x => x.TargetUserId == userId.Value);
        }

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderByDescending(x => x.ChangedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip((pagination.Page - 1) * pagination.PageSize)
            .Take(pagination.PageSize)
            .Select(x => new OrganizationAccessAuditResponse(
                x.Id,
                x.TargetUserId,
                x.ChangedByUserId,
                x.Role.ToString(),
                x.PreviousIsActive,
                x.IsActive,
                x.Reason,
                x.UnassignedTickets,
                x.RevokedInvitations,
                x.ChangedAtUtc))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResponse<OrganizationAccessAuditResponse>(
            items,
            pagination.Page,
            pagination.PageSize,
            totalCount));
    }

    private Task<OrganizationRole?> GetActorRoleAsync(
        Guid organizationId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        return _db.OrganizationMemberships
            .AsNoTracking()
            .Where(x =>
                x.OrganizationId == organizationId &&
                x.UserId == userId &&
                x.IsActive &&
                _db.Users.Any(user =>
                    user.Id == userId && user.IsActive))
            .Select(x => (OrganizationRole?)x.Role)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static bool CanManage(OrganizationRole? role)
    {
        return role is OrganizationRole.Owner or OrganizationRole.Manager;
    }

    private bool TryGetUserId(out Guid userId)
    {
        var value =
            User.FindFirstValue("sub") ??
            User.FindFirstValue(ClaimTypes.NameIdentifier);

        return Guid.TryParse(value, out userId);
    }

    private ObjectResult Failure(
        int status,
        string code,
        string detail)
    {
        return StatusCode(
            status,
            ApiErrors.Create(HttpContext, status, code, detail));
    }
}