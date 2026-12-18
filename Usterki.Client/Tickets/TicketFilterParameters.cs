using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public static class TicketFilterParameters
{

    public static TicketFilterQuery Snapshot(TicketFilterQuery source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new TicketFilterQuery
        {
            Status = source.Status,
            Category = source.Category,
            BuildingId = source.BuildingId,
            UnitId = source.UnitId,
            AssignedTechnicianId = source.AssignedTechnicianId,
            UnassignedOnly = source.UnassignedOnly,
            Search = source.Search?.Trim(),
            CreatedFromUtc = source.CreatedFromUtc,
            CreatedToUtc = source.CreatedToUtc,
            Sort = source.Sort
        };
    }

    public static string BuildQuery(TicketFilterQuery source)
    {
        var filters = Snapshot(source);
        Validator.ValidateObject(filters, new ValidationContext(filters), validateAllProperties: true);
        var values = new List<string>();
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value))
                values.Add($"{name}={Uri.EscapeDataString(value)}");
        }

        Add("Sort", filters.Sort);
        Add("Status", filters.Status);
        Add("Category", filters.Category);
        Add("Search", filters.Search);
        Add("BuildingId", filters.BuildingId?.ToString("D"));
        Add("UnitId", filters.UnitId?.ToString("D"));
        Add("AssignedTechnicianId", filters.AssignedTechnicianId?.ToString("D"));
        if (filters.UnassignedOnly) Add("UnassignedOnly", "true");
        Add("CreatedFromUtc", filters.CreatedFromUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        Add("CreatedToUtc", filters.CreatedToUtc?.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
        return string.Join("&", values);
    }
}
