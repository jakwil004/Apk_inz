namespace Usterki.Mobile.Services;

public interface IPushPlatform
{
    bool IsSupported { get; }
    Task<bool> RequestPermissionAsync();
    bool HasPermission { get; }
    Task<string> RegisterAsync(CancellationToken cancellationToken);
    Task UnregisterAsync(CancellationToken cancellationToken);
    void ClearDisplayedNotifications();
}

public sealed class UnsupportedPushPlatform : IPushPlatform
{
    public bool IsSupported => false;
    public bool HasPermission => false;
    public Task<bool> RequestPermissionAsync() => Task.FromResult(false);
    public Task<string> RegisterAsync(CancellationToken cancellationToken) =>
        Task.FromException<string>(new PlatformNotSupportedException("Push jest dostępny w tej wersji na Androidzie."));
    public Task UnregisterAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public void ClearDisplayedNotifications() { }
}
