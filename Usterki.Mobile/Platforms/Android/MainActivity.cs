using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Usterki.Client.Notifications;
using Usterki.Mobile.Services;

namespace Usterki.Mobile;

[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation |
        ConfigChanges.UiMode | ConfigChanges.ScreenLayout |
        ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault, Intent.CategoryBrowsable },
    DataScheme = "usterki", DataHost = "invite")]
public class MainActivity : MauiAppCompatActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        AndroidPushPlatform.EnsureChannel();
        if (savedInstanceState is null) HandleIntent(Intent);
    }

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleIntent(intent);
    }

    private static void HandleIntent(Intent? intent)
    {
        if (intent is null) return;
        if (intent.Action == Intent.ActionView)
            ExternalOpenRequests.ReceiveInvitation(intent.DataString);

        ExternalOpenRequests.ReceiveNotification(intent.GetStringExtra(PushNotificationPayload.NotificationIdKey));
        intent.RemoveExtra(PushNotificationPayload.NotificationIdKey);
        intent.SetData(null);
    }
}
