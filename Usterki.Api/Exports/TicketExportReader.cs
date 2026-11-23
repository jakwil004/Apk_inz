using Microsoft.EntityFrameworkCore;
using Usterki.Api.Queries;
using Usterki.Contracts.Tickets;
using Usterki.Infrastructure.Exports;
using Usterki.Infrastructure.Persistence;
using Usterki.Infrastructure.Queries;

namespace Usterki.Api.Exports;

public sealed class TicketExportReader
{
    public const int MaxRows = 2000;

    private readonly AppDbContext _db;

    public TicketExportReader(AppDbContext db)
    {
        _db = db;
    }

    public Task<List<TicketExportRow>> ReadAsync(
        Guid organizationId,
        Guid userId,
        TicketFilterQuery filters,
        CancellationToken cancellationToken,
        int maxRows = MaxRows)
    {
        if (maxRows < 1 || maxRows > MaxRows)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRows));
        }
        return _db.Tickets

            .AsNoTracking()
            .VisibleTo(_db, userId)
            .Where(ticket =>
                ticket.Unit.Building.OrganizationId == organizationId)
            .ApplyFilters(filters)
            .ApplySorting(filters.Sort)
            .Take(maxRows + 1)
            .Select(ticket => new TicketExportRow(
                ticket.Id,
                ticket.Unit.Building.Name,
                ticket.Unit.Number,
                ticket.Title,
                ticket.Description,
                ticket.LocationDetails,
                ticket.Category.ToString(),
                ticket.Status.ToString(),
                ticket.CreatedAtUtc,
                ticket.ReporterId,
                ticket.AssignedTechnicianId))
            .ToListAsync(cancellationToken);
    }
}