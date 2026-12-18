using Usterki.Client.Exports;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public sealed partial class AdminTicketsClient
{
    public Task<ExportFileContent> ExportAsync(
        Guid organizationId,
        TicketFilterQuery appliedFilters,
        TicketExportFormat format,
        CancellationToken cancellationToken = default)
    {
        var path = OrganizationPath(organizationId);
        var extension = format switch
        {
            TicketExportFormat.Csv => "csv",
            TicketExportFormat.Pdf => "pdf",
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        var query = TicketFilterParameters.BuildQuery(appliedFilters);
        return _api.DownloadExportAsync(
            $"{path}/tickets/export/{extension}?{query}", format, cancellationToken);
    }
}
