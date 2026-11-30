using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
namespace Usterki.Client;

public sealed class ApiClient
{
    private readonly HttpClient _http;
    private readonly AuthSession _session;

    public ApiClient(
        HttpClient http,
        AuthSession session)
    {
        _http = http;
        _session = session;
    }

    public async Task<T> GetAsync<T>(
        string path,
        CancellationToken cancellationToken = default)
    {
        var baseAddress = _http.BaseAddress
            ?? throw new InvalidOperationException("Brak adresu API.");

        var uri = new Uri(baseAddress, path);

        //chronimy token przed wysłaniem do innego serwera
        if (uri.Scheme != baseAddress.Scheme ||
            !string.Equals(
                uri.IdnHost,
                baseAddress.IdnHost,
                StringComparison.OrdinalIgnoreCase) ||
            uri.Port != baseAddress.Port ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new ArgumentException(
                "Żądanie musi wskazywać skonfigurowane API.",
                nameof(path));
        }

        var grant = await _session.GetAccessAsync(cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", grant.Token);

        using var response = await _http.SendAsync(
            request,
            cancellationToken);

        if (!_session.IsCurrent(grant))
        {
            throw new SessionExpiredException();
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            await _session.RejectAsync(grant);
        }

        await ApiRequestException.EnsureSuccessAsync(
            response,
            cancellationToken);

        var result = await response.Content.ReadFromJsonAsync<T>(
            cancellationToken: cancellationToken);

        if (!_session.IsCurrent(grant))
        {
            throw new SessionExpiredException();
        }

        return result
            ?? throw new InvalidDataException(
                "API zwróciło pustą odpowiedź.");
    }
    public async Task<TResponse> PostAsync<TRequest, TResponse>(
    string path,
    TRequest body,
    CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(body);

        var baseAddress = _http.BaseAddress
            ?? throw new InvalidOperationException(
                "Nie skonfigurowano adresu API.");

        var uri = new Uri(baseAddress, path);

        //sprawdzenie adresu przed wysłąniem tokenu
        if (uri.Scheme != Uri.UriSchemeHttps ||
            uri.Scheme != baseAddress.Scheme ||
            !string.Equals(
                uri.IdnHost,
                baseAddress.IdnHost,
                StringComparison.OrdinalIgnoreCase) ||
            uri.Port != baseAddress.Port ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException(
                "Żądanie musi być skierowane do skonfigurowanego API.");
        }

        var grant = await _session.GetAccessAsync(cancellationToken);

        if (!_session.IsCurrent(grant))
        {
            throw new SessionExpiredException();
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(body)
        };

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", grant.Token);

        try
        {
            
            using var response = await _http.SendAsync(
                request,
                cancellationToken);

            if (!_session.IsCurrent(grant))
            {
                throw new SessionExpiredException();
            }

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _session.RejectAsync(grant);
                throw new SessionExpiredException();
            }

            await ApiRequestException.EnsureSuccessAsync(
                response,
                cancellationToken);

            var result = await response.Content
                .ReadFromJsonAsync<TResponse>(
                    cancellationToken: cancellationToken);

            if (!_session.IsCurrent(grant))
            {
                throw new SessionExpiredException();
            }

            return result ?? throw new InvalidDataException(
                "API zwróciło pustą odpowiedź.");
        }
        catch (Exception exception) when (
            exception is HttpRequestException or
                OperationCanceledException or
                JsonException or
                InvalidDataException ||
            exception is ApiRequestException apiException &&
                (int)apiException.StatusCode >= 500)
        {
            throw new ApiWriteUncertainException(exception);
        }
    }
}