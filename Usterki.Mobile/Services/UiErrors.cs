using Usterki.Client;

namespace Usterki.Mobile.Services;

public static class UiErrors
{
    public static string Describe(Exception exception)
    {
        return exception switch
        {
            ApiRequestException api => api.Message,

            SessionExpiredException session => session.Message,

            CredentialStorageException storage => storage.Message,

            HttpRequestException =>
                "Nie można połączyć się z serwerem. " +
                "Sprawdź połączenie i spróbuj ponownie.",

            OperationCanceledException =>
                "Przekroczono czas oczekiwania. Spróbuj ponownie.",

            _ => "Nie udało się wykonać operacji."
        };
    }
}