using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Usterki.Client;

public interface IRefreshTokenStore
{
    Task<string?> ReadAsync();

    Task WriteAsync(string refreshToken);

    Task ClearAsync();
}

public sealed class SessionExpiredException : Exception
{
    public SessionExpiredException(
        string message = "Zaloguj się ponownie.",
        Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public sealed class CredentialStorageException : Exception
{
    public CredentialStorageException(
        string message,
        Exception innerException)
        : base(message, innerException)
    {
    }
}

internal sealed record AccessGrant(
    string Token,
    long Generation);

public sealed class ApiRequestException : Exception
{
    public HttpStatusCode StatusCode { get; }

    public string? Code { get; }

    public ApiRequestException(
        HttpStatusCode statusCode,
        string? code,
        string message)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
    }

    internal static async Task EnsureSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        ProblemBody? problem = null;

        try
        {
            problem = await response.Content
                .ReadFromJsonAsync<ProblemBody>(
                    cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            //jak odpowiedź nie jest json to nie pokazujemy szczegółów
        }

        var fallback = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized =>
                "Sesja jest nieprawidłowa. Zaloguj się ponownie.",

            HttpStatusCode.Forbidden =>
                "Nie masz uprawnień do wykonania tej operacji.",

            HttpStatusCode.NotFound =>
                "Nie znaleziono wskazanych danych.",

            HttpStatusCode.TooManyRequests =>
                "Zbyt wiele prób. Spróbuj ponownie za chwilę.",

            HttpStatusCode.BadRequest =>
                "Sprawdź wprowadzone dane.",

            _ => "Nie udało się wykonać operacji."
        };

        //nie pokazujemy szczegółów błędów serwera
        var message = (int)response.StatusCode >= 500
            ? fallback
            : problem?.Detail ?? problem?.Message ?? fallback;

        throw new ApiRequestException(
            response.StatusCode,
            problem?.Code,
            message);
    }

    private sealed class ProblemBody
    {
        public ProblemBody()
        {
        }

        public string? Code { get; set; }

        public string? Detail { get; set; }

        public string? Message { get; set; }
    }
}