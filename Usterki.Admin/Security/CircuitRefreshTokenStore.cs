using Usterki.Client;

namespace Usterki.Admin.Security;

public sealed class CircuitRefreshTokenStore : IRefreshTokenStore, IDisposable
{
    private string? _token;

    public Task<string?> ReadAsync() => Task.FromResult(Volatile.Read(ref _token));

    public Task WriteAsync(string refreshToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        Volatile.Write(ref _token, refreshToken);
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        Volatile.Write(ref _token, null);
        return Task.CompletedTask;
    }

    public void Dispose() => Volatile.Write(ref _token, null);
}
