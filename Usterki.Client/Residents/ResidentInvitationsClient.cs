using System.ComponentModel.DataAnnotations;
using Usterki.Contracts.Residents;

namespace Usterki.Client.Residents;

public sealed class ResidentInvitationsClient
{
    private readonly ApiClient _api;

    public ResidentInvitationsClient(ApiClient api)
    {
        _api = api;
    }

    public async Task<AcceptedResidentInvitationResponse> AcceptAsync(
        AcceptResidentInvitationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalized = new AcceptResidentInvitationRequest
        {

            Token = request.Token?.Trim() ?? string.Empty
        };

        Validator.ValidateObject(
            normalized,
            new ValidationContext(normalized),
            validateAllProperties: true);

        var result = await _api.PostAsync<
            AcceptResidentInvitationRequest,
            AcceptedResidentInvitationResponse>(
                "api/invitations/accept",
                normalized,
                cancellationToken);

        if (result.OrganizationId == Guid.Empty || result.UnitId == Guid.Empty)
        {
            throw new ApiWriteUncertainException(
                new InvalidDataException(
                    "API nie zwróciło organizacji i lokalu z zaproszenia."));
        }

        return result;
    }
}
