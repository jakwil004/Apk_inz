using System;
using System.Collections.Generic;
using System.Text;
using Usterki.Domain.Enums;

namespace Usterki.Domain.Entities;

public sealed class OrganizationAccessAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OrganizationId { get; set; }

    public Guid TargetUserId { get; set; }

    public Guid ChangedByUserId { get; set; }

    public OrganizationRole Role { get; set; }

    public bool? PreviousIsActive { get; set; }

    public bool IsActive { get; set; }

    public string Reason { get; set; } = string.Empty;

    public int UnassignedTickets { get; set; }

    public int RevokedInvitations { get; set; }

    public DateTime ChangedAtUtc { get; set; } = DateTime.UtcNow;
}