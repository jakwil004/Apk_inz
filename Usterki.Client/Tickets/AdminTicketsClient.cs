using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Usterki.Client.Photos;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public sealed partial class AdminTicketsClient
{
    private readonly ApiClient _api;

    public AdminTicketsClient(ApiClient api) => _api = api;

    public async Task<PagedResponse<TicketResponse>> GetTicketsAsync(
        Guid organizationId, TicketListQuery filters,
        CancellationToken cancellationToken = default)
    {
        var result = await _api.GetAsync<PagedResponse<TicketResponse>>(
            $"{OrganizationPath(organizationId)}/tickets?{BuildQuery(filters)}",
            cancellationToken);

        if (result.Items.Any(ticket => ticket.OrganizationId != organizationId))
            throw new InvalidDataException("API zwróciło zgłoszenie innej organizacji.");

        return result;
    }

    public async Task<TicketResponse> GetTicketAsync(
        Guid organizationId, Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        var result = await _api.GetAsync<TicketResponse>(
            TicketPath(ticketId), cancellationToken);
        EnsureTicket(result, organizationId, ticketId);
        return result;
    }

    public async Task<TicketResponse> ChangeStatusAsync(
        Guid organizationId, Guid ticketId, ChangeTicketStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = new ChangeTicketStatusRequest
        {
            Status = request.Status?.Trim() ?? string.Empty,
            Reason = request.Reason?.Trim() ?? string.Empty,
            ExpectedVersion = request.ExpectedVersion
        };
        Validate(body);
        var result = await _api.PatchAsync<ChangeTicketStatusRequest, TicketResponse>(
            $"{OrganizationTicketPath(organizationId, ticketId)}/status",
            body, cancellationToken);
        EnsureWrittenTicket(result, organizationId, ticketId);
        return result;
    }

    public async Task<TicketResponse> ChangeAssignmentAsync(
        Guid organizationId, Guid ticketId, ChangeTicketAssignmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = new ChangeTicketAssignmentRequest
        {
            TechnicianId = request.TechnicianId,
            Reason = request.Reason?.Trim() ?? string.Empty,
            ExpectedVersion = request.ExpectedVersion
        };
        Validate(body);
        if (body.TechnicianId == Guid.Empty)
            throw new ValidationException("Wybierz serwisanta albo opcję bez przydziału.");

        var result = await _api.PutAsync<ChangeTicketAssignmentRequest, TicketResponse>(
            $"{OrganizationTicketPath(organizationId, ticketId)}/assignment",
            body, cancellationToken);
        EnsureWrittenTicket(result, organizationId, ticketId);
        return result;
    }

    public Task<PagedResponse<TicketCommentResponse>> GetCommentsAsync(
        Guid ticketId, int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<PagedResponse<TicketCommentResponse>>(
            $"{TicketPath(ticketId)}/comments?{Pagination(page, pageSize)}", cancellationToken);

    public async Task<TicketCommentResponse> AddCommentAsync(
        Guid ticketId, CreateTicketCommentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = new CreateTicketCommentRequest
        {
            Content = request.Content?.Trim() ?? string.Empty
        };
        Validate(body);
        var result = await _api.PostAsync<CreateTicketCommentRequest, TicketCommentResponse>(
            $"{TicketPath(ticketId)}/comments", body, cancellationToken);
        if (result.TicketId != ticketId || result.Id == Guid.Empty)
        {
            throw new ApiWriteUncertainException(new InvalidDataException(
                "API nie zwróciło potwierdzenia komentarza dla tego zgłoszenia."));
        }
        return result;
    }

    public Task<PagedResponse<TicketStatusHistoryResponse>> GetStatusHistoryAsync(
        Guid ticketId, int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<PagedResponse<TicketStatusHistoryResponse>>(
            $"{TicketPath(ticketId)}/status-history?{Pagination(page, pageSize)}", cancellationToken);

    public Task<PagedResponse<TicketAssignmentHistoryResponse>> GetAssignmentHistoryAsync(
        Guid organizationId, Guid ticketId, int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<PagedResponse<TicketAssignmentHistoryResponse>>(
            $"{OrganizationTicketPath(organizationId, ticketId)}/assignment-history?" +
            Pagination(page, pageSize), cancellationToken);

    public Task<List<TicketPhotoResponse>> GetPhotosAsync(
        Guid ticketId, CancellationToken cancellationToken = default) =>
        _api.GetAsync<List<TicketPhotoResponse>>($"{TicketPath(ticketId)}/photos", cancellationToken);

    public Task<PhotoContent> DownloadPhotoAsync(
        Guid ticketId, Guid photoId, CancellationToken cancellationToken = default)
    {
        RequireId(photoId);
        return _api.DownloadPhotoAsync($"{TicketPath(ticketId)}/photos/{photoId:D}", cancellationToken);
    }

    
    public static string BuildQuery(TicketListQuery filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        Validate(filters);
        return $"Page={filters.Page.ToString(CultureInfo.InvariantCulture)}&" +
               $"PageSize={filters.PageSize.ToString(CultureInfo.InvariantCulture)}&" +
               TicketFilterParameters.BuildQuery(filters);
    }

    private static string Pagination(int page, int pageSize)
    {
        Validate(new PaginationQuery { Page = page, PageSize = pageSize });
        return $"Page={page.ToString(CultureInfo.InvariantCulture)}&PageSize={pageSize.ToString(CultureInfo.InvariantCulture)}";
    }

    private static string OrganizationPath(Guid id)
    {
        RequireId(id);
        return $"api/organizations/{id:D}";
    }

    private static string TicketPath(Guid id)
    {
        RequireId(id);
        return $"api/tickets/{id:D}";
    }

    private static string OrganizationTicketPath(Guid organizationId, Guid ticketId)
    {
        RequireId(ticketId);
        return $"{OrganizationPath(organizationId)}/tickets/{ticketId:D}";
    }

    private static void RequireId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Identyfikator nie może być pusty.", nameof(id));
    }

    private static void Validate(object value) =>
        Validator.ValidateObject(value, new ValidationContext(value), validateAllProperties: true);

    private static void EnsureTicket(TicketResponse result, Guid organizationId, Guid ticketId)
    {
        if (result.Id != ticketId || result.OrganizationId != organizationId || result.Version < 1)
            throw new InvalidDataException("API zwróciło nieprawidłowe dane zgłoszenia.");
    }

    private static void EnsureWrittenTicket(TicketResponse result, Guid organizationId, Guid ticketId)
    {
        try { EnsureTicket(result, organizationId, ticketId); }
        catch (InvalidDataException exception) { throw new ApiWriteUncertainException(exception); }
    }
}
