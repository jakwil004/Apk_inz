using Usterki.Client.Notifications;
using Usterki.Client.Residents;

namespace Usterki.Mobile.Services;

public static class ExternalOpenRequests
{
    private static readonly object Gate = new();
    private static string? _invitation;
    private static Guid? _notification;
    public static event Action? Changed;

    public static void ReceiveInvitation(string? uri)
    {
        if (!InvitationLink.TryParse(uri, out var token)) return;
        lock (Gate) _invitation = token;
        Changed?.Invoke();
    }
    public static void ReceiveNotification(string? value)
    {
        if (!PushNotificationPayload.TryParseNotificationId(value, out var id)) return;
        lock (Gate) _notification = id;
        Changed?.Invoke();
    }
    public static string? TakeInvitation()
    {
        lock (Gate) { var value = _invitation; _invitation = null; return value; }
    }
    public static Guid? TakeNotification()
    {
        lock (Gate) { var value = _notification; _notification = null; return value; }
    }
    public static void ClearNotifications() { lock (Gate) _notification = null; }
}
