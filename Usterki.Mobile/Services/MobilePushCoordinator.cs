using System.Net;
using Usterki.Client;
using Usterki.Client.Notifications;

namespace Usterki.Mobile.Services;

public sealed class MobilePushCoordinator(AuthSession session, PushDevicesClient devices, IPushPlatform platform)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private const string RecordKey = "push.device-record.v1";
    private Guid? _deviceId;
    private Guid? _userId;
    private DateTime _nextSync;
    public string? Notice { get; private set; }
    public bool Supported => platform.IsSupported;
    public bool Enabled => session.User is { } user && Preferences.Default.Get(Key(user.Id), false);
    private static string Key(Guid userId) => $"push.enabled.{userId:N}";

    public async Task EnableAsync()
    {
        if (!Supported) throw new PlatformNotSupportedException("Push jest dostępny na Androidzie.");
        var user = session.User ?? throw new SessionExpiredException();
        if (!await platform.RequestPermissionAsync())
        {
            Notice = "Brak zgody na powiadomienia. Możesz ją zmienić w ustawieniach Androida.";
            return;
        }
        if (session.User?.Id != user.Id) throw new SessionExpiredException();
        Preferences.Default.Set(Key(user.Id), true);
        _nextSync = DateTime.MinValue;
        await SynchronizeAsync();
    }

    public async Task SynchronizeAsync()
    {
        if (!Supported || !Enabled || !platform.HasPermission || DateTime.UtcNow < _nextSync) return;
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            var user = session.User;
            if (user is null || !Enabled) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var fid = await platform.RegisterAsync(timeout.Token);
            if (session.User?.Id != user.Id) return;
            var record = await devices.RegisterAsync(fid, timeout.Token);
            if (session.User?.Id != user.Id) return;
            _deviceId = record.Id;
            _userId = user.Id;
            Preferences.Default.Set(RecordKey, $"{user.Id:D}|{record.Id:D}");
            _nextSync = DateTime.UtcNow.AddMinutes(30);
            Notice = "Urządzenie zarejestrowano do powiadomień.";
        }
        catch (ApiRequestException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            Notice = "Instalacja jest związana z inną sesją. Wyloguj poprzednie konto przy dostępnym API i spróbuj ponownie.";
            _nextSync = DateTime.UtcNow.AddMinutes(2);
        }
        catch (Exception)
        {
            Notice = "Nie udało się potwierdzić rejestracji push. Sprawdź Firebase i połączenie z API, następnie włącz powiadomienia ponownie.";
            _nextSync = DateTime.UtcNow.AddMinutes(2);
        }
        finally { _gate.Release(); }
    }

    public void SessionChanged()
    {
        _nextSync = DateTime.MinValue;
        if (session.User is null) platform.ClearDisplayedNotifications();
    }

    public async Task DisableAsync()
    {
        await _gate.WaitAsync();
        try
        {
            var user = session.User;
            if (user is not null) Preferences.Default.Set(Key(user.Id), false);
            if (_deviceId is null && user is not null)
            {
                var saved = Preferences.Default.Get(RecordKey, string.Empty).Split('|');
                if (saved.Length == 2 && Guid.TryParse(saved[0], out var owner) && owner == user.Id &&
                    Guid.TryParse(saved[1], out var recordId)) { _userId = owner; _deviceId = recordId; }
            }
            var confirmed = true;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                if (_deviceId is Guid id && user?.Id == _userId)
                    await devices.UnregisterAsync(id, timeout.Token);
            }
            catch (ApiRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { }
            catch (Exception) { confirmed = false; }
            try { await platform.UnregisterAsync(timeout.Token); }
            catch (Exception) { confirmed = false; }
            platform.ClearDisplayedNotifications();
            ExternalOpenRequests.ClearNotifications();
            if (confirmed) { Preferences.Default.Remove(RecordKey); _deviceId = _userId = null; }
            _nextSync = DateTime.MinValue;
            Notice = confirmed ? "Powiadomienia wyłączone." :
                "Wyłączono lokalne próby rejestracji. Nie potwierdzono odłączenia od serwera; ponów przy dostępnym internecie.";
        }
        finally { _gate.Release(); }
    }

    public async Task<bool> LogoutAsync()
    {
        await DisableAsync();
        return await session.LogoutAsync();
    }
}
