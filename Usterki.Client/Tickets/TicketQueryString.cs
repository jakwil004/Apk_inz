using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public static class TicketQueryString
{
    public static string BuildMinePath(TicketListQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        Validator.ValidateObject(
            query,
            new ValidationContext(query),
            validateAllProperties: true);

        var parameters = new List<string>();

        void Add(string name, string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            parameters.Add(
                $"{Uri.EscapeDataString(name)}=" +
                $"{Uri.EscapeDataString(value)}");
        }

        Add("Page", query.Page.ToString(CultureInfo.InvariantCulture));
        Add("PageSize", query.PageSize.ToString(CultureInfo.InvariantCulture));
        Add("Sort", query.Sort);
        Add("Status", query.Status);
        Add("Category", query.Category);
        Add("Search", query.Search?.Trim());

        Add("BuildingId", query.BuildingId?.ToString("D"));
        Add("UnitId", query.UnitId?.ToString("D"));
        Add("AssignedTechnicianId",
            query.AssignedTechnicianId?.ToString("D"));

        if (query.UnassignedOnly)
        {
            Add("UnassignedOnly", "true");
        }

        Add(
            "CreatedFromUtc",
            query.CreatedFromUtc?.ToUniversalTime()
                .ToString("O", CultureInfo.InvariantCulture));

        Add(
            "CreatedToUtc",
            query.CreatedToUtc?.ToUniversalTime()
                .ToString("O", CultureInfo.InvariantCulture));

        return "api/tickets/mine?" + string.Join("&", parameters);
    }
}