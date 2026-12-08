using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Usterki.Contracts.Organizations;
using Usterki.Domain.Entities;
using Usterki.Domain.Enums;
using Usterki.Infrastructure.Persistence;

namespace Usterki.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/me/organizations")]
public sealed class MyOrganizationsController : ControllerBase
{
    private readonly AppDbContext _db;

    public MyOrganizationsController(AppDbContext db)
    {
        _db = db;
    }

    [HttpPost]
    public async Task<ActionResult<CreatedOrganizationResponse>> Create(
        CreateOwnedOrganizationRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers["Cache-Control"] = "no-store";

        if (!Guid.TryParse(
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value,
                out var userId))
        {
            return Unauthorized();
        }

        var name = request.Name.Trim();

        if (name.Length == 0)
        {
            ModelState.AddModelError(nameof(request.Name), "Podaj nazwę organizacji.");
            return ValidationProblem(ModelState);
        }

        await using var transaction =
            await _db.Database.BeginTransactionAsync(cancellationToken);

        if (!await _db.Users.AnyAsync(
                user => user.Id == userId && user.IsActive,
                cancellationToken))
        {
            return Unauthorized();
        }


        var organization = new Organization { Name = name };
        _db.Organizations.Add(organization);
        _db.OrganizationMemberships.Add(new OrganizationMembership
        {
            OrganizationId = organization.Id,
            UserId = userId,
            Role = OrganizationRole.Owner,
            IsActive = true,
            JoinedAtUtc = DateTime.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return StatusCode(StatusCodes.Status201Created,
            new CreatedOrganizationResponse(organization.Id, organization.Name));
    }
}
