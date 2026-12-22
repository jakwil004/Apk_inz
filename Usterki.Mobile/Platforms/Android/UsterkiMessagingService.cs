using Android.App;
using Android.Content;
using AndroidX.Core.App;
using Firebase.Messaging;
using Usterki.Client.Notifications;
namespace Usterki.Mobile;

[Service(Exported = false)]
[IntentFilter(new[] { "com.google.firebase.MESSAGING_EVENT" })]
public sealed class UsterkiMessagingService : FirebaseMessagingService
{
    public override void OnRegistered(string firebaseInstallationId) =>
        AndroidPushPlatform.Registered(firebaseInstallationId);

    public override void OnMessageReceived(RemoteMessage message)
    {
        if (!message.Data.TryGetValue(PushNotificationPayload.NotificationIdKey, out var raw) ||
            !PushNotificationPayload.TryParseNotificationId(raw, out var id)) return;
        var manager = NotificationManagerCompat.From(this);
        if (manager?.AreNotificationsEnabled() != true) return;
        AndroidPushPlatform.EnsureChannel();
        using var intent = new Intent(this, typeof(MainActivity));
        intent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        intent.SetData(Android.Net.Uri.Parse($"usterki://notification/{id:D}"));
        intent.PutExtra(PushNotificationPayload.NotificationIdKey, id.ToString("D"));
        using var pending = PendingIntent.GetActivity(this, 0, intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        using var builder = new NotificationCompat.Builder(this, AndroidPushPlatform.ChannelId);
        builder.SetSmallIcon(Resource.Drawable.ic_stat_usterki);
        builder.SetContentTitle("Usterki");
        builder.SetContentText("Masz nowe powiadomienie w aplikacji.");
        builder.SetContentIntent(pending);
        builder.SetAutoCancel(true);
        using var notification = builder.Build();
        if (notification is null) return;
        manager.Notify(id.ToString("D"), 0, notification);
    }
}
