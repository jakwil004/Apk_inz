using System.ComponentModel.DataAnnotations;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public sealed class TechnicianTicketsClient
{
    private readonly ApiClient _api;

    public TechnicianTicketsClient(ApiClient api)
    {
        _api = api;
    }

    public Task<PagedResponse<TicketResponse>> GetAssignedAsync(
        TicketListQuery filters,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filters);

        var sourcePath = TicketQueryString.BuildMinePath(filters);
        var queryStart = sourcePath.IndexOf('?');

        var path = "api/tickets/assigned";

        if (queryStart >= 0)
        {
            path += sourcePath[queryStart..];
        }

        return _api.GetAsync<PagedResponse<TicketResponse>>(
            path,
            cancellationToken);
    }

    public Task<TechnicianTicketDetailsResponse> GetByIdAsync(
        Guid ticketId,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        return _api.GetAsync<TechnicianTicketDetailsResponse>(
            $"api/technician/tickets/{ticketId:D}",
            cancellationToken);
    }

    public Task<TechnicianTicketDetailsResponse> ChangeStatusAsync(
        Guid ticketId,
        ChangeTicketStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        ValidateTicketId(ticketId);

        ArgumentNullException.ThrowIfNull(request);

        var normalized = new ChangeTicketStatusRequest
        {
            Status = (request.Status ?? string.Empty).Trim(),
            Reason = (request.Reason ?? string.Empty).Trim(),
            ExpectedVersion = request.ExpectedVersion
        };

        Validator.ValidateObject(
            normalized,
            new ValidationContext(normalized),
            validateAllProperties: true);

        return _api.PatchAsync<
            ChangeTicketStatusRequest,
            TechnicianTicketDetailsResponse>(
                $"api/technician/tickets/{ticketId:D}/status",
                normalized,
                cancellationToken);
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