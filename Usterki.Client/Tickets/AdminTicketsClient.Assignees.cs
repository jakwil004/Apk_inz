using Usterki.Contracts.Properties;
using Usterki.Contracts.Tickets;

namespace Usterki.Client.Tickets;

public sealed partial class AdminTicketsClient
{
    public Task<PagedResponse<TicketAssigneeOptionResponse>> GetTechniciansAsync(
        Guid organizationId, int page = 1, int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        _api.GetAsync<PagedResponse<TicketAssigneeOptionResponse>>(
            $"{OrganizationPath(organizationId)}/ticket-assignees?{Pagination(page, pageSize)}",
            cancellationToken);

    public async Task<TicketAssigneeOptionResponse?> FindTechnicianAsync(
        Guid organizationId, Guid userId, CancellationToken cancellationToken = default)
    {
        RequireId(userId);
        var result = await _api.GetAsync<PagedResponse<TicketAssigneeOptionResponse>>(
            $"{OrganizationPath(organizationId)}/ticket-assignees?Page=1&PageSize=1&UserId={userId:D}",
            cancellationToken);
        return result.Items.SingleOrDefault();
    }
}
