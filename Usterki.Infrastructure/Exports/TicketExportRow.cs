using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Infrastructure.Exports;

public sealed record TicketExportRow(
    Guid Id,
    string BuildingName,
    string UnitNumber,
    string Title,
    string Description,
    string LocationDetails,
    string Category,
    string Status,
    DateTime CreatedAtUtc,
    Guid ReporterId,
    Guid? AssignedTechnicianId);