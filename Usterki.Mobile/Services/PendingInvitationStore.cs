using System.Text.Json;
using Usterki.Client.Residents;

namespace Usterki.Mobile.Services;

public sealed class PendingInvitationStore
{
    private const string Key = "usterki.pending-invitation.v1";
    public async Task SaveAsync(string token)
    {
        if (!InvitationLink.IsValidToken(token)) throw new ArgumentException("Nieprawidłowy kod zaproszenia.");
        await SecureStorage.Default.SetAsync(Key, JsonSerializer.Serialize(
            new Pending(token, DateTime.UtcNow.AddDays(1))));
    }
    public async Task<string?> ReadAsync()
    {
        var json = await SecureStorage.Default.GetAsync(Key);
        if (json is null) return null;
        try
        {
            var pending = JsonSerializer.Deserialize<Pending>(json);
            if (pending is not null && pending.ExpiresAtUtc > DateTime.UtcNow && InvitationLink.IsValidToken(pending.Token))
                return pending.Token;
        }
        catch (JsonException) { }
        Clear();
        return null;
    }
    public void Clear() => SecureStorage.Default.Remove(Key);
    private sealed record Pending(string Token, DateTime ExpiresAtUtc);
}
