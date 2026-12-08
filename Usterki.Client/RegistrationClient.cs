using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Usterki.Contracts.Auth;

namespace Usterki.Client;

public sealed class RegistrationClient
{
    private readonly HttpClient _http;
    private readonly Uri _baseAddress;

    public RegistrationClient(HttpClient http)
    {
        ArgumentNullException.ThrowIfNull(http);

        var address = http.BaseAddress;

        if (address is null ||
            !address.IsAbsoluteUri ||
            address.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(address.UserInfo) ||
            !string.IsNullOrEmpty(address.Query) ||
            !string.IsNullOrEmpty(address.Fragment))
        {
            throw new ArgumentException(
                "HttpClient musi mieć poprawny adres bazowy API z HTTPS.",
                nameof(http));
        }

        _http = http;
        _baseAddress = address;
    }

    public async Task<RegisterResponse> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalized = new RegisterRequest
        {
            FirstName = request.FirstName?.Trim() ?? string.Empty,
            LastName = request.LastName?.Trim() ?? string.Empty,
            Email = request.Email?.Trim() ?? string.Empty,

            Password = request.Password ?? string.Empty
        };

        Validate(normalized);

        var result = await PostAsync<RegisterRequest, RegisterResponse>(
            "api/auth/register",
            normalized,
            cancellationToken);

        if (result.UserId == Guid.Empty)
        {
            throw new ApiWriteUncertainException(
                new InvalidDataException(
                    "API nie zwróciło identyfikatora utworzonego konta."));
        }

        return result;
    }

    public async Task<RegisterOwnerResponse> RegisterOwnerAsync(
        RegisterOwnerRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalized = new RegisterOwnerRequest
        {
            FirstName = request.FirstName?.Trim() ?? string.Empty,
            LastName = request.LastName?.Trim() ?? string.Empty,
            Email = request.Email?.Trim() ?? string.Empty,
            Password = request.Password ?? string.Empty,
            OrganizationName = request.OrganizationName?.Trim() ?? string.Empty
        };

        Validate(normalized);

        var result = await PostAsync<RegisterOwnerRequest, RegisterOwnerResponse>(
            "api/auth/register-owner",
            normalized,
            cancellationToken);

        if (result.UserId == Guid.Empty || result.OrganizationId == Guid.Empty)
        {
            throw new ApiWriteUncertainException(
                new InvalidDataException(
                    "API nie zwróciło identyfikatorów konta i organizacji."));
        }

        return result;
    }

    private async Task<TResponse> PostAsync<TRequest, TResponse>(
        string path,
        TRequest body,
        CancellationToken cancellationToken)
        where TResponse : class
    {

        if (_http.DefaultRequestHeaders.Authorization is not null)
        {
            throw new InvalidOperationException(
                "Nie ustawiaj Authorization w DefaultRequestHeaders. " +
                "Rejestracja korzysta z publicznego endpointu.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(_baseAddress, path))
        {
            Content = JsonContent.Create(body)
        };

        cancellationToken.ThrowIfCancellationRequested();

        try
        {

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseContentRead,
                cancellationToken);

            await ApiRequestException.EnsureSuccessAsync(
                response,
                cancellationToken);

            if (response.StatusCode != HttpStatusCode.Created)
            {
                throw new InvalidDataException(
                    "API zwróciło nieoczekiwany wynik rejestracji.");
            }

            return await response.Content.ReadFromJsonAsync<TResponse>(
                cancellationToken: cancellationToken)
                ?? throw new InvalidDataException(
                    "API zwróciło pustą odpowiedź rejestracji.");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or IOException or
                OperationCanceledException or JsonException or
                InvalidDataException ||
            exception is ApiRequestException apiException &&
                (int)apiException.StatusCode >= 500)
        {
            throw new ApiWriteUncertainException(exception);
        }
    }

    private static void Validate(object request)
    {
        Validator.ValidateObject(
            request,
            new ValidationContext(request),
            validateAllProperties: true);
    }
}
