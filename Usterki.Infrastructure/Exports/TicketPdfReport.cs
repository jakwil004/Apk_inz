using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Infrastructure.Exports;

public sealed record TicketPdfReport(
    Guid ReportId,
    string OrganizationName,
    DateTime GeneratedAtUtc,
    string FilterDescription,
    IReadOnlyList<TicketExportRow> Rows);