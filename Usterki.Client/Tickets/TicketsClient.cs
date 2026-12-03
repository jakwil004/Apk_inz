using System.ComponentModel.DataAnnotations;
using Usterki.Client.Photos;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Residents;
using Usterki.Contracts.Tickets;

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
        ArgumentNullException.ThrowIfNull(query);

        var path = TicketQueryString.BuildMinePath(query);

        return _api.GetAsync<PagedResponse<TicketResponse>>(
            path,
            cancellationToken);
    }

    public Task<TicketResponse> GetByIdAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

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
        var path = BuildPagePath(
            ticketId,
            "comments",
            page,
            pageSize);

        return _api.GetAsync<PagedResponse<TicketCommentResponse>>(
            path,
            cancellationToken);
    }

    public Task<PagedResponse<TicketStatusHistoryResponse>>
        GetStatusHistoryAsync(
            Guid ticketId,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default)
    {
        var path = BuildPagePath(
            ticketId,
            "status-history",
            page,
            pageSize);

        return _api.GetAsync<PagedResponse<TicketStatusHistoryResponse>>(
            path,
            cancellationToken);
    }

    public Task<TicketCommentResponse> AddCommentAsync(
        Guid ticketId,
        CreateTicketCommentRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        ArgumentNullException.ThrowIfNull(request);

        var normalized = new CreateTicketCommentRequest
        {
            Content = (request.Content ?? string.Empty).Trim()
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

    public Task<PagedResponse<MyUnitResponse>> GetReportableUnitsAsync(
        PaginationQuery pagination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pagination);

        Validator.ValidateObject(
            pagination,
            new ValidationContext(pagination),
            validateAllProperties: true);

        var path = FormattableString.Invariant(
            $"api/me/units?Page={pagination.Page}&PageSize={pagination.PageSize}");

        return _api.GetAsync<PagedResponse<MyUnitResponse>>(
            path,
            cancellationToken);
    }

    public Task<IReadOnlyList<TicketCategoryResponse>> GetCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        return _api.GetAsync<IReadOnlyList<TicketCategoryResponse>>(
            "api/ticket-categories",
            cancellationToken);
    }

    public Task<TicketResponse> CreateAsync(
        Guid unitId,
        CreateTicketRequest request,
        CancellationToken cancellationToken = default)
    {
        if (unitId == Guid.Empty)
        {
            throw new ArgumentException(
                "Wybierz lokal.",
                nameof(unitId));
        }

        ArgumentNullException.ThrowIfNull(request);

        var normalized = new CreateTicketRequest
        {
            Title = (request.Title ?? string.Empty).Trim(),
            Description =
                (request.Description ?? string.Empty).Trim(),
            LocationDetails =
                (request.LocationDetails ?? string.Empty).Trim(),
            Category = (request.Category ?? string.Empty).Trim()
        };

        Validator.ValidateObject(
            normalized,
            new ValidationContext(normalized),
            validateAllProperties: true);

        return _api.PostAsync<CreateTicketRequest, TicketResponse>(
            $"api/units/{unitId:D}/tickets",
            normalized,
            cancellationToken);
    }

    public Task<IReadOnlyList<TicketPhotoResponse>> GetPhotosAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        return _api.GetAsync<IReadOnlyList<TicketPhotoResponse>>(
            $"api/tickets/{ticketId:D}/photos",
            cancellationToken);
    }

    public Task<TicketPhotoResponse> UploadPhotoAsync(
        Guid ticketId,
        PhotoContent photo,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        ArgumentNullException.ThrowIfNull(photo);

        return _api.UploadPhotoAsync<TicketPhotoResponse>(
            $"api/tickets/{ticketId:D}/photos",
            photo,
            cancellationToken);
    }

    public Task<PhotoContent> DownloadPhotoAsync(
        Guid ticketId,
        Guid photoId,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        if (photoId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator zdjęcia nie może być pusty.",
                nameof(photoId));
        }

        return _api.DownloadPhotoAsync(
            $"api/tickets/{ticketId:D}/photos/{photoId:D}",
            cancellationToken);
    }

    private static string BuildPagePath(
        Guid ticketId,
        string collection,
        int page,
        int pageSize)
    {
        ValidateTicketId(ticketId);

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

    private static void ValidateTicketId(Guid ticketId)
    {
        if (ticketId == Guid.Empty)
        {
            throw new ArgumentException(
                "Identyfikator zgłoszenia nie może być pusty.",
                nameof(ticketId));
        }
    }
}