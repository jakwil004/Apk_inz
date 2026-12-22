namespace Usterki.Client.Notifications;

public static class PushNotificationPayload
{
    public const string NotificationIdKey = "notificationId";

    public static bool TryParseNotificationId(string? value, out Guid notificationId)
    {
        notificationId = Guid.Empty;

        return value is { Length: 36 } &&
               Guid.TryParseExact(value, "D", out notificationId) &&
               notificationId != Guid.Empty;
    }
}
