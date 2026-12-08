using System.ComponentModel.DataAnnotations;

namespace Usterki.Contracts.Organizations;

public sealed class CreateOwnedOrganizationRequest
{
    [Required, StringLength(200)]
    public string Name { get; set; } = string.Empty;
}

public sealed record CreatedOrganizationResponse(
    Guid OrganizationId,
    string OrganizationName);
