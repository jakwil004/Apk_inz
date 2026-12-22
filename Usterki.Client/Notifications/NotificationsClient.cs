using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Usterki.Contracts.Notifications;
using Usterki.Contracts.Properties;

namespace Usterki.Client.Notifications;

public sealed class NotificationsClient
{
    private readonly ApiClient _api;

    public NotificationsClient(ApiClient api) => _api = api;

    public Task<PagedResponse<NotificationResponse>> GetMineAsync(
        int page = 1,
        int pageSize = 20,
        bool unreadOnly = false,
        CancellationToken cancellationToken = default)
    {
        var pagination = new PaginationQuery { Page = page, PageSize = pageSize };
        Validator.ValidateObject(pagination, new ValidationContext(pagination), validateAllProperties: true);

        var path = "api/notifications?Page=" + page.ToString(CultureInfo.InvariantCulture) +
                   "&PageSize=" + pageSize.ToString(CultureInfo.InvariantCulture) +
                   "&unreadOnly=" + (unreadOnly ? "true" : "false");

        return _api.GetAsync<PagedResponse<NotificationResponse>>(path, cancellationToken);
    }

    public async Task<NotificationResponse> GetByIdAsync(
        Guid notificationId, CancellationToken cancellationToken = default)
    {
        RequireId(notificationId);
        var result = await _api.GetAsync<NotificationResponse>(
            $"api/notifications/{notificationId:D}", cancellationToken);

        if (result.Id != notificationId || result.TicketId == Guid.Empty)
            throw new InvalidDataException("API zwróciło nieprawidłowe dane powiadomienia.");

        return result;
    }

    public async Task<int> GetUnreadCountAsync(CancellationToken cancellationToken = default)
    {
        var result = await _api.GetAsync<UnreadNotificationsCountResponse>(
            "api/notifications/unread-count", cancellationToken);

        if (result.Count < 0)
            throw new InvalidDataException("API zwróciło nieprawidłową liczbę powiadomień.");

        return result.Count;
    }

    public Task MarkAsReadAsync(Guid notificationId, CancellationToken cancellationToken = default)
    {
        RequireId(notificationId);
        return _api.PatchNoContentAsync($"api/notifications/{notificationId:D}/read", cancellationToken);
    }

    private static void RequireId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Identyfikator powiadomienia nie może być pusty.", nameof(id));
    }
}
