using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Usterki.Api.Authorization;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;
using Usterki.Domain.Enums;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Controllers;

[ApiController]
[Authorize(Policy = AuthorizationPolicies.ManageTickets)]
[Route("api/organizations/{organizationId:guid}/ticket-assignees")]
public sealed class TicketAssigneesController : ControllerBase
{
    private readonly AppDbContext _db;

    public TicketAssigneesController(AppDbContext db) => _db = db;

    [HttpGet]
    public async Task<ActionResult<PagedResponse<TicketAssigneeOptionResponse>>> GetAll(
        Guid organizationId,
        [FromQuery] PaginationQuery pagination,
        [FromQuery] Guid? userId,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";
        var subject = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(subject, out var actorId)) return Unauthorized();

        //sprawdzenie uprawnień użytkownika w organizacji
        var canManage = await (
            from membership in _db.OrganizationMemberships
            join actor in _db.Users on membership.UserId equals actor.Id
            where membership.OrganizationId == organizationId &&
                  membership.UserId == actorId && membership.IsActive && actor.IsActive &&
                  (membership.Role == OrganizationRole.Owner || membership.Role == OrganizationRole.Manager)
            select membership.UserId
        ).AnyAsync(cancellationToken);

        if (!canManage) return Forbid();
        if (userId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(userId), "Identyfikator serwisanta nie może być pusty.");
            return ValidationProblem(ModelState);
        }

        var query =
            from membership in _db.OrganizationMemberships.AsNoTracking()
            join technician in _db.Users.AsNoTracking() on membership.UserId equals technician.Id
            where membership.OrganizationId == organizationId &&
                  membership.Role == OrganizationRole.Technician &&
                  membership.IsActive && technician.IsActive
            select technician;

        if (userId is Guid selectedId)
            query = query.Where(technician => technician.Id == selectedId);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderBy(technician => technician.LastName)
            .ThenBy(technician => technician.FirstName)
            .ThenBy(technician => technician.Id)
            .Skip((pagination.Page - 1) * pagination.PageSize)
            .Take(pagination.PageSize)
            .Select(technician => new TicketAssigneeOptionResponse(
                technician.Id,
                technician.FirstName + " " + technician.LastName,
                technician.Email ?? string.Empty))
            .ToListAsync(cancellationToken);

        return Ok(new PagedResponse<TicketAssigneeOptionResponse>(
            items, pagination.Page, pagination.PageSize, totalCount));
    }
}
