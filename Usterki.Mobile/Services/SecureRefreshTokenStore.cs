using System.Security.Cryptography;
using System.Text;
using Microsoft.Maui.Storage;
using Usterki.Client;

namespace Usterki.Mobile.Services;

public sealed class SecureRefreshTokenStore : IRefreshTokenStore
{
    private readonly string _key;

    public SecureRefreshTokenStore(Uri apiAddress)
    {
        var originHash = SHA256.HashData(
            Encoding.UTF8.GetBytes(apiAddress.AbsoluteUri));

        _key = "usterki.refresh.v1." +
               Convert.ToHexString(originHash);
    }

    public async Task<string?> ReadAsync()
    {
        try
        {
            return await SecureStorage.Default.GetAsync(_key);
        }
        catch (Exception)
        {
            await ClearAsync();
            return null;
        }
    }

    public async Task WriteAsync(string refreshToken)
    {
        try
        {
            await SecureStorage.Default.SetAsync(
                _key,
                refreshToken);
        }
        catch (Exception exception)
        {
            throw new CredentialStorageException(
                "Nie można bezpiecznie zapisać sesji na urządzeniu.",
                exception);
        }
    }

    public Task ClearAsync()
    {
        try
        {
            SecureStorage.Default.Remove(_key);
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            throw new CredentialStorageException(
                "Nie można usunąć zapisanej sesji z urządzenia.",
                exception);
        }
    }
}