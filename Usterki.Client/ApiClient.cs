using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Usterki.Client.Exports;
using Usterki.Client.Photos;

namespace Usterki.Client;

public sealed class ApiClient
{
    private readonly HttpClient _http;
    private readonly AuthSession _session;

    public ApiClient(HttpClient http, AuthSession session)
    {
        _http = http;
        _session = session;
    }

    public Task<T> GetAsync<T>(string path, CancellationToken cancellationToken = default)
    {
        return SendAsync<T>(HttpMethod.Get, path,
            contentFactory: null, readResponse: ReadJsonAsync<T>,
            isWrite: false, cancellationToken: cancellationToken);
    }

    public Task<TResponse> PostAsync<TRequest, TResponse>(
        string path, TRequest body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return SendAsync<TResponse>(HttpMethod.Post, path,
            contentFactory: () => JsonContent.Create(body),
            readResponse: ReadJsonAsync<TResponse>,
            isWrite: true, cancellationToken: cancellationToken);
    }

    public Task<TResponse> PutAsync<TRequest, TResponse>(
        string path, TRequest body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return SendAsync<TResponse>(HttpMethod.Put, path,
            contentFactory: () => JsonContent.Create(body),
            readResponse: ReadJsonAsync<TResponse>,
            isWrite: true, cancellationToken: cancellationToken);
    }

    public Task<TResponse> PatchAsync<TRequest, TResponse>(
        string path, TRequest body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return SendAsync<TResponse>(HttpMethod.Patch, path,
            contentFactory: () => JsonContent.Create(body),
            readResponse: ReadJsonAsync<TResponse>,
            isWrite: true, cancellationToken: cancellationToken);
    }

    
    public Task PatchNoContentAsync(string path, CancellationToken cancellationToken = default)
    {
        return SendAsync<bool>(HttpMethod.Patch, path,
            contentFactory: null,
            readResponse: static (response, _) =>
            {
                if (response.StatusCode != HttpStatusCode.NoContent)
                    throw new InvalidDataException("API nie potwierdziło operacji odpowiedzią 204.");
                return Task.FromResult(true);
            },
            isWrite: true, cancellationToken: cancellationToken);
    }

    
    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        return SendAsync<bool>(HttpMethod.Delete, path,
            contentFactory: null,
            readResponse: static (_, _) => Task.FromResult(true),
            isWrite: true, cancellationToken: cancellationToken);
    }

    public Task<TResponse> UploadPhotoAsync<TResponse>(
        string path, PhotoContent photo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(photo);
        return SendAsync<TResponse>(HttpMethod.Post, path,
            contentFactory: () =>
            {
                var form = new MultipartFormDataContent();
                var file = new ReadOnlyMemoryContent(photo.Bytes);
                file.Headers.ContentType = new MediaTypeHeaderValue(photo.ContentType);
                form.Add(file, "File", photo.FileName);
                return form;
            },
            readResponse: ReadJsonAsync<TResponse>,
            isWrite: true, cancellationToken: cancellationToken);
    }

    public Task<PhotoContent> DownloadPhotoAsync(
        string path, CancellationToken cancellationToken = default)
    {
        return SendAsync<PhotoContent>(HttpMethod.Get, path,
            contentFactory: null,
            readResponse: async (response, token) =>
            {
                if (response.Content.Headers.ContentLength is > PhotoContent.MaxSizeBytes)
                    throw new InvalidDataException("Zdjęcie przekracza limit 10 MiB.");

                await using var stream = await response.Content.ReadAsStreamAsync(token);
                return await PhotoContent.ReadAsync(stream, token);
            },
            isWrite: false, cancellationToken: cancellationToken);
    }

    public Task<ExportFileContent> DownloadExportAsync(
        string path, TicketExportFormat format, CancellationToken cancellationToken = default)
    {
        _ = ExportFileContent.MediaType(format);
        return SendAsync<ExportFileContent>(HttpMethod.Get, path,
            contentFactory: null,
            readResponse: (response, token) => ExportFileContent.ReadAsync(response, format, token),
            isWrite: false, cancellationToken: cancellationToken,
            inspectResponse: TicketExportRejectedException.ThrowIfRejectedAsync);
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method, string path, Func<HttpContent>? contentFactory,
        Func<HttpResponseMessage, CancellationToken, Task<T>> readResponse,
        bool isWrite, CancellationToken cancellationToken,
        Func<HttpResponseMessage, CancellationToken, Task>? inspectResponse = null)
    {
        var uri = ResolveApiUri(path);
        var grant = await _session.GetAccessAsync(cancellationToken);

        void EnsureCurrentSession()
        {
            if (!_session.IsCurrent(grant))
                throw new SessionExpiredException();
        }

        EnsureCurrentSession();

        using var request = new HttpRequestMessage(method, uri)
        {
            Content = contentFactory?.Invoke()
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", grant.Token);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_http.Timeout != Timeout.InfiniteTimeSpan)
            deadline.CancelAfter(_http.Timeout);

        var token = deadline.Token;
        token.ThrowIfCancellationRequested();

        try
        {
            using var response = await _http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, token);
            EnsureCurrentSession();

            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                await _session.RejectAsync(grant);
                throw new SessionExpiredException();
            }

            if (inspectResponse is not null)
                await inspectResponse(response, token);

            await ApiRequestException.EnsureSuccessAsync(response, token);
            var result = await readResponse(response, token);
            EnsureCurrentSession();
            return result;
        }
        catch (Exception exception) when (isWrite &&
            (exception is HttpRequestException or IOException or
                OperationCanceledException or JsonException ||
             exception is InvalidDataException ||
             exception is ApiRequestException apiException &&
                (int)apiException.StatusCode >= 500))
        {
            throw new ApiWriteUncertainException(exception);
        }
    }

    private Uri ResolveApiUri(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var baseAddress = _http.BaseAddress
            ?? throw new InvalidOperationException("Nie skonfigurowano adresu API.");
        var uri = new Uri(baseAddress, path);

        if (uri.Scheme != Uri.UriSchemeHttps ||
            uri.Scheme != baseAddress.Scheme ||
            !string.Equals(uri.IdnHost, baseAddress.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            uri.Port != baseAddress.Port || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException(
                "Żądanie może być wysłane tylko do skonfigurowanego API.");
        }

        return uri;
    }

    private static async Task<T> ReadJsonAsync<T>(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var result = await response.Content.ReadFromJsonAsync<T>(
            cancellationToken: cancellationToken);
        return result ?? throw new InvalidDataException("API zwróciło pustą odpowiedź.");
    }
}
