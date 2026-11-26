using System;
using System.Collections.Generic;
using System.Text;
using System.ComponentModel.DataAnnotations;

namespace Usterki.Contracts.Members;

public sealed class MemberListQuery
{
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    public bool? IsActive { get; init; }

    [RegularExpression("^(Owner|Manager|Resident|Technician)$")]
    public string? Role { get; init; }
}

public sealed class AddManagerRequest
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required]
    [StringLength(1000, MinimumLength = 3)]
    public string Reason { get; init; } = string.Empty;
}

public sealed class ChangeMemberAccessRequest
{
    //ochrona przed zawieszeniem samego siebie
    [Required]
    public bool? IsActive { get; init; }

    [Required]
    [StringLength(1000, MinimumLength = 3)]
    public string Reason { get; init; } = string.Empty;
}

public sealed record OrganizationMemberResponse(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string Role,
    bool IsActive,
    bool IsAccountActive,
    DateTime JoinedAtUtc);

public sealed record MemberAccessChangeResponse(
    Guid UserId,
    bool IsActive,
    bool Changed,
    int UnassignedTickets,
    int RevokedInvitations);

public sealed record OrganizationAccessAuditResponse(
    Guid Id,
    Guid TargetUserId,
    Guid ChangedByUserId,
    string Role,
    bool? PreviousIsActive,
    bool IsActive,
    string Reason,
    int UnassignedTickets,
    int RevokedInvitations,
    DateTime ChangedAtUtc);