using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Usterki.Contracts.Auth;

namespace Usterki.Client;

public sealed class AuthSession : IDisposable
{
    private readonly HttpClient _http;
    private readonly IRefreshTokenStore _store;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private AuthResponse? _tokens;
    private CurrentUserResponse? _user;
    private bool _initialized;
    private long _generation;

    public CurrentUserResponse? User => Volatile.Read(ref _user);

    public string? Notice { get; private set; }

    public event Action? Changed;

    public AuthSession(
        HttpClient http,
        IRefreshTokenStore store,
        TimeProvider clock)
    {
        if (http.BaseAddress is null ||
            !http.BaseAddress.IsAbsoluteUri ||
            http.BaseAddress.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException(
                "Klient API wymaga bezwzględnego adresu HTTPS.",
                nameof(http));
        }

        _http = http;
        _store = store;
        _clock = clock;
    }

    public Task LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        return WithLockAsync(async () =>
        {
            await ClearLocalLockedAsync();

            _initialized = true;
            Notice = null;

            var tokens = await PostAuthAsync(
                "api/auth/login",
                request,
                cancellationToken);

            var user = await LoadUserAsync(
                tokens.AccessToken,
                cancellationToken);

            
            await _store.WriteAsync(tokens.RefreshToken);

            _tokens = tokens;
            Volatile.Write(ref _user, user);

            return true;
        }, cancellationToken);
    }

    public Task RestoreAsync(
        CancellationToken cancellationToken = default)
    {
        return WithLockAsync(async () =>
        {
            await RestoreLockedAsync(cancellationToken);
            return true;
        }, cancellationToken);
    }

    public Task RefreshProfileAsync(
        CancellationToken cancellationToken = default)
    {
        return WithLockAsync(async () =>
        {
            await RestoreLockedAsync(cancellationToken);
            await EnsureFreshTokenLockedAsync(cancellationToken);

            try
            {
                var user = await LoadUserAsync(
                    _tokens!.AccessToken,
                    cancellationToken);

                Volatile.Write(ref _user, user);
            }
            catch (ApiRequestException exception)
                when (exception.StatusCode == HttpStatusCode.Unauthorized)
            {
                await ClearLocalLockedAsync();

                Notice = "Sesja wygasła. Zaloguj się ponownie.";

                throw new SessionExpiredException(Notice, exception);
            }

            return true;
        }, cancellationToken);
    }

    public Task<bool> LogoutAsync(
        CancellationToken cancellationToken = default)
    {
        return WithLockAsync(async () =>
        {
            var serverConfirmed = false;

            try
            {
                if (_tokens is not null)
                {
                    await EnsureFreshTokenLockedAsync(cancellationToken);

                    using var request = new HttpRequestMessage(
                        HttpMethod.Post,
                        "api/auth/logout");

                    request.Headers.Authorization =
                        new AuthenticationHeaderValue(
                            "Bearer",
                            _tokens!.AccessToken);

                    using var response = await _http.SendAsync(
                        request,
                        cancellationToken);

                    serverConfirmed =
                        response.StatusCode == HttpStatusCode.NoContent;
                }
            }
            catch (Exception exception)
                when (exception is
                    HttpRequestException or
                    OperationCanceledException or
                    ApiRequestException or
                    SessionExpiredException)
            {
                //przy problemie z siecią usuwamy lokalną sesję
            }
            finally
            {
                await ClearLocalLockedAsync();

                _initialized = true;

                Notice = serverConfirmed
                    ? "Wylogowano."
                    : "Wylogowano na tym urządzeniu. " +
                      "Nie udało się potwierdzić zakończenia sesji na serwerze.";
            }

            return serverConfirmed;
        }, cancellationToken);
    }

    internal Task<AccessGrant> GetAccessAsync(
        CancellationToken cancellationToken)
    {
        return WithLockAsync(async () =>
        {
            await RestoreLockedAsync(cancellationToken);

            if (User is null)
            {
                throw new SessionExpiredException();
            }

            await EnsureFreshTokenLockedAsync(cancellationToken);

            return new AccessGrant(
                _tokens!.AccessToken,
                Interlocked.Read(ref _generation));
        }, cancellationToken);
    }

    internal bool IsCurrent(AccessGrant grant)
    {
        return grant.Generation == Interlocked.Read(ref _generation);
    }

    internal Task RejectAsync(AccessGrant grant)
    {
        return WithLockAsync(async () =>
        {
            //spóźniona odpowiedź starego żądania nie może wylogować nowo rozpoczętej sesji
            if (IsCurrent(grant) &&
                _tokens?.AccessToken == grant.Token)
            {
                await ClearLocalLockedAsync();

                _initialized = true;
                Notice = "Sesja wygasła. Zaloguj się ponownie.";
            }

            return true;
        }, CancellationToken.None);
    }

    private async Task RestoreLockedAsync(
        CancellationToken cancellationToken)
    {
        if (_initialized)
        {
            return;
        }

        try
        {
            if (_tokens is null)
            {
                var refreshToken = await _store.ReadAsync();

                if (string.IsNullOrWhiteSpace(refreshToken))
                {
                    _initialized = true;
                    return;
                }

                await RotateLockedAsync(
                    refreshToken,
                    cancellationToken);
            }

            await EnsureFreshTokenLockedAsync(cancellationToken);

            var user = await LoadUserAsync(
                _tokens!.AccessToken,
                cancellationToken);

            Volatile.Write(ref _user, user);

            _initialized = true;
        }
        catch (SessionExpiredException)
        {
            _initialized = true;
        }
        catch (ApiRequestException exception)
            when (exception.StatusCode == HttpStatusCode.Unauthorized)
        {
            await ClearLocalLockedAsync();

            _initialized = true;
            Notice = "Sesja wygasła. Zaloguj się ponownie.";
        }
    }

    private async Task EnsureFreshTokenLockedAsync(
        CancellationToken cancellationToken)
    {
        if (_tokens is null)
        {
            throw new SessionExpiredException();
        }

        var now = _clock.GetUtcNow().UtcDateTime;

        if (_tokens.ExpiresAtUtc > now.AddSeconds(60))
        {
            return;
        }

        if (_tokens.RefreshTokenExpiresAtUtc <= now)
        {
            await ClearLocalLockedAsync();

            Notice = "Sesja wygasła. Zaloguj się ponownie.";

            throw new SessionExpiredException(Notice);
        }

        await RotateLockedAsync(
            _tokens.RefreshToken,
            cancellationToken);
    }

    private async Task RotateLockedAsync(
        string refreshToken,
        CancellationToken cancellationToken)
    {
        //nie pozostawiamy starego tokenu do automatycznego ponowienia
        await _store.ClearAsync();

        _tokens = null;

        try
        {
            var next = await PostAuthAsync(
                "api/auth/refresh",
                new RefreshRequest
                {
                    RefreshToken = refreshToken
                },
                cancellationToken);

            if (next.RefreshToken == refreshToken)
            {
                throw new InvalidDataException(
                    "API nie zrotowało refresh tokenu.");
            }

            await _store.WriteAsync(next.RefreshToken);

            _tokens = next;
        }
        catch (Exception exception)
        {
            ClearMemory();

            Notice =
                "Nie udało się odnowić sesji. Zaloguj się ponownie.";

            throw new SessionExpiredException(Notice, exception);
        }
    }

    private async Task<AuthResponse> PostAuthAsync<T>(
        string path,
        T body,
        CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(
            path,
            body,
            cancellationToken);

        await ApiRequestException.EnsureSuccessAsync(
            response,
            cancellationToken);

        var tokens = await response.Content
            .ReadFromJsonAsync<AuthResponse>(
                cancellationToken: cancellationToken);

        var now = _clock.GetUtcNow().UtcDateTime;

        if (tokens is null ||
            string.IsNullOrWhiteSpace(tokens.AccessToken) ||
            string.IsNullOrWhiteSpace(tokens.RefreshToken) ||
            !string.Equals(
                tokens.TokenType,
                "Bearer",
                StringComparison.OrdinalIgnoreCase) ||
            tokens.ExpiresAtUtc <= now ||
            tokens.RefreshTokenExpiresAtUtc <= now)
        {
            throw new InvalidDataException(
                "API zwróciło nieprawidłową odpowiedź uwierzytelniania.");
        }

        return tokens;
    }

    private async Task<CurrentUserResponse> LoadUserAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "api/auth/me");

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);

        using var response = await _http.SendAsync(
            request,
            cancellationToken);

        await ApiRequestException.EnsureSuccessAsync(
            response,
            cancellationToken);

        var user = await response.Content
            .ReadFromJsonAsync<CurrentUserResponse>(
                cancellationToken: cancellationToken);

        if (user is null ||
            user.Id == Guid.Empty ||
            user.Organizations is null)
        {
            throw new InvalidDataException(
                "API zwróciło nieprawidłowe dane użytkownika.");
        }

        return user;
    }

    private async Task ClearLocalLockedAsync()
    {
        //nie wyloguj tylko błąd
        await _store.ClearAsync();

        ClearMemory();
    }

    private void ClearMemory()
    {
        _tokens = null;

        Interlocked.Increment(ref _generation);
        Volatile.Write(ref _user, null);
    }

    private async Task<T> WithLockAsync<T>(
        Func<Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);

        var previousUser = User;

        try
        {
            return await operation();
        }
        finally
        {
            _gate.Release();

            if (!ReferenceEquals(previousUser, User))
            {
                Changed?.Invoke();
            }
        }
    }

    public void Dispose()
    {
        _gate.Dispose();
    }
}