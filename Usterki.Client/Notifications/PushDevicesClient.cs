using System.ComponentModel.DataAnnotations;
using Usterki.Contracts.Notifications;

namespace Usterki.Client.Notifications;

public sealed class PushDevicesClient
{
    private readonly ApiClient _api;

    public PushDevicesClient(ApiClient api) => _api = api;

    public async Task<PushDeviceResponse> RegisterAsync(
        string firebaseInstallationId,
        CancellationToken cancellationToken = default)
    {
        var request = new RegisterPushDeviceRequest
        {
            FirebaseInstallationId = firebaseInstallationId?.Trim() ?? string.Empty
        };

        Validator.ValidateObject(request, new ValidationContext(request), validateAllProperties: true);
        if (request.FirebaseInstallationId.Any(char.IsWhiteSpace))
            throw new ValidationException("Identyfikator instalacji nie może zawierać białych znaków.");

        var result = await _api.PutAsync<RegisterPushDeviceRequest, PushDeviceResponse>(
            "api/push-devices", request, cancellationToken);

        if (result.Id == Guid.Empty)
            throw new ApiWriteUncertainException(new InvalidDataException(
                "API nie zwróciło identyfikatora rejestracji urządzenia."));

        return result;
    }

    public Task UnregisterAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        if (deviceId == Guid.Empty)
            throw new ArgumentException("Identyfikator rejestracji nie może być pusty.", nameof(deviceId));

        return _api.DeleteAsync($"api/push-devices/{deviceId:D}", cancellationToken);
    }
}
