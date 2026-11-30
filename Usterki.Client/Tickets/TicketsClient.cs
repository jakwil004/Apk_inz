using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;
using System.ComponentModel.DataAnnotations;

namespace Usterki.Client.Tickets;

public sealed class TicketsClient
{
    private readonly ApiClient _api;

    public TicketsClient(ApiClient api)
    {
        _api = api;
    }

    public Task<PagedResponse<TicketResponse>> GetMineAsync(
        TicketListQuery query,
        CancellationToken cancellationToken = default)
    {
        return _api.GetAsync<PagedResponse<TicketResponse>>(
            TicketQueryString.BuildMinePath(query),
            cancellationToken);
    }

    public Task<TicketResponse> GetByIdAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        if (ticketId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator zgłoszenia nie może być pusty.",
                nameof(ticketId));
        }

        return _api.GetAsync<TicketResponse>(
            $"api/tickets/{ticketId:D}",
            cancellationToken);
    }
    public Task<PagedResponse<TicketCommentResponse>> GetCommentsAsync(
    Guid ticketId,
    int page = 1,
    int pageSize = 20,
    CancellationToken cancellationToken = default)
    {
        return _api.GetAsync<PagedResponse<TicketCommentResponse>>(
            BuildPagePath(ticketId, "comments", page, pageSize),
            cancellationToken);
    }

    public Task<PagedResponse<TicketStatusHistoryResponse>> GetStatusHistoryAsync(
        Guid ticketId,
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        return _api.GetAsync<PagedResponse<TicketStatusHistoryResponse>>(
            BuildPagePath(ticketId, "status-history", page, pageSize),
            cancellationToken);
    }

    public Task<TicketCommentResponse> AddCommentAsync(
        Guid ticketId,
        CreateTicketCommentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (ticketId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator zgłoszenia nie może być pusty.",
                nameof(ticketId));
        }

        ArgumentNullException.ThrowIfNull(request);

        var normalized = new CreateTicketCommentRequest
        {
            Content = request.Content?.Trim() ?? string.Empty
        };

        Validator.ValidateObject(
            normalized,
            new ValidationContext(normalized),
            validateAllProperties: true);

        return _api.PostAsync<
            CreateTicketCommentRequest,
            TicketCommentResponse>(
                $"api/tickets/{ticketId:D}/comments",
                normalized,
                cancellationToken);
    }

    private static string BuildPagePath(
        Guid ticketId,
        string collection,
        int page,
        int pageSize)
    {
        if (ticketId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator zgłoszenia nie może być pusty.",
                nameof(ticketId));
        }

        var pagination = new PaginationQuery
        {
            Page = page,
            PageSize = pageSize
        };

        Validator.ValidateObject(
            pagination,
            new ValidationContext(pagination),
            validateAllProperties: true);

        return FormattableString.Invariant(
            $"api/tickets/{ticketId:D}/{collection}?Page={page}&PageSize={pageSize}");
    }
}