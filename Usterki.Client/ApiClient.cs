using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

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
}