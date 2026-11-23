using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Domain.Entities;

public sealed class TicketExportAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid ExportedByUserId { get; set; }

    public string Format { get; set; } = string.Empty;

    public int RowCount { get; set; }

    public string FiltersJson { get; set; } = string.Empty;

    public DateTime GeneratedAtUtc { get; set; } = DateTime.UtcNow;
}