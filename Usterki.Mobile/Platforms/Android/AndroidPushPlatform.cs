using Android.App;
using Android.OS;
using AndroidX.Core.App;
using Firebase.Messaging;
using Usterki.Mobile.Services;

namespace Usterki.Mobile;

public sealed class AndroidPushPlatform : IPushPlatform
{
    internal const string ChannelId = "usterki_updates";
    private static TaskCompletionSource<string>? _registration;
    public bool IsSupported => true;
    public bool HasPermission => NotificationManagerCompat.From(Android.App.Application.Context)?.AreNotificationsEnabled() == true;

    public async Task<bool> RequestPermissionAsync()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33))
            await Permissions.RequestAsync<PushPermission>();
        EnsureChannel();
        return HasPermission;
    }

    public async Task<string> RegisterAsync(CancellationToken cancellationToken)
    {
        if (Firebase.FirebaseApp.InitializeApp(Android.App.Application.Context) is null)
            throw new InvalidOperationException("Brak konfiguracji google-services.json.");
        EnsureChannel();
        var waiter = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _registration, waiter)?.TrySetCanceled();
        try
        {
            FirebaseMessaging.Instance.AutoInitEnabled = false;
            await CompleteAsync(FirebaseMessaging.Instance.Register(), cancellationToken);
            return await waiter.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        }
        finally { Interlocked.CompareExchange(ref _registration, null, waiter); }
    }

    internal static void Registered(string fid) => Volatile.Read(ref _registration)?.TrySetResult(fid);

    public async Task UnregisterAsync(CancellationToken cancellationToken)
    {
        if (Firebase.FirebaseApp.InitializeApp(Android.App.Application.Context) is null) return;
        FirebaseMessaging.Instance.AutoInitEnabled = false;
        await CompleteAsync(FirebaseMessaging.Instance.Unregister(), cancellationToken);
    }

    public void ClearDisplayedNotifications() =>
        NotificationManagerCompat.From(Android.App.Application.Context)?.CancelAll();

    internal static void EnsureChannel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        var manager = (NotificationManager?)Android.App.Application.Context.GetSystemService(Android.Content.Context.NotificationService);
        using var channel = new NotificationChannel(ChannelId, "Aktualizacje zgłoszeń", NotificationImportance.Default);
        manager?.CreateNotificationChannel(channel);
    }

    private static async Task CompleteAsync(Android.Gms.Tasks.Task task, CancellationToken token)
    {
        var listener = new CompletionListener();
        task.AddOnCompleteListener(listener);
        await listener.Completion.Task.WaitAsync(token);
    }

    private sealed class CompletionListener : Java.Lang.Object, Android.Gms.Tasks.IOnCompleteListener
    {
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void OnComplete(Android.Gms.Tasks.Task task)
        {
            if (task.IsSuccessful) Completion.TrySetResult(true);
            else if (task.IsCanceled) Completion.TrySetCanceled();
            else Completion.TrySetException((Exception?)task.Exception ?? new InvalidOperationException("Rejestracja Firebase nie powiodła się."));
        }
    }

    public sealed class PushPermission : Permissions.BasePlatformPermission
    {
        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            OperatingSystem.IsAndroidVersionAtLeast(33)
                ? [(Android.Manifest.Permission.PostNotifications, true)] : [];
    }
}
