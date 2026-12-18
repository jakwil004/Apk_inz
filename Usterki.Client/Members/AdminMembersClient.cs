using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Usterki.Contracts.Members;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Technicians;

namespace Usterki.Client.Members;

public sealed class AdminMembersClient
{
    private readonly ApiClient _api;

    public AdminMembersClient(ApiClient api) => _api = api;

    public async Task<PagedResponse<OrganizationMemberResponse>> GetMembersAsync(
        Guid organizationId,
        MemberListQuery filters,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        var query = BuildQuery(filters);
        var result = await _api.GetAsync<PagedResponse<OrganizationMemberResponse>>(
            $"api/organizations/{organizationId:D}/members?{query}",
            cancellationToken);
        CheckPage(result, filters.Page, filters.PageSize);
        return result;
    }

    public async Task<OrganizationMemberResponse> AddManagerAsync(
        Guid organizationId,
        AddManagerRequest request,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        ArgumentNullException.ThrowIfNull(request);
        var normalized = new AddManagerRequest
        {
            Email = request.Email?.Trim() ?? string.Empty,
            Reason = request.Reason?.Trim() ?? string.Empty
        };
        Validate(normalized);

        var result = await _api.PostAsync<AddManagerRequest, OrganizationMemberResponse>(
            $"api/organizations/{organizationId:D}/members/managers",
            normalized,
            cancellationToken);

        if (result.UserId == Guid.Empty || result.Role != "Manager" || !result.IsActive)
        {
            throw UncertainResponse();
        }

        return result;
    }

    public Task<TechnicianResponse> AddTechnicianAsync(
        Guid organizationId,
        string email,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        var request = new AddTechnicianRequest
        {
            Email = email?.Trim() ?? string.Empty
        };
        Validate(request);

        return _api.PostAsync<AddTechnicianRequest, TechnicianResponse>(
            $"api/organizations/{organizationId:D}/technicians",
            request,
            cancellationToken);
    }

    public async Task<MemberAccessChangeResponse> ChangeAccessAsync(
        Guid organizationId,
        Guid memberUserId,
        ChangeMemberAccessRequest request,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        RequireId(memberUserId);
        ArgumentNullException.ThrowIfNull(request);
        var normalized = new ChangeMemberAccessRequest
        {
            IsActive = request.IsActive,
            Reason = request.Reason?.Trim() ?? string.Empty
        };
        Validate(normalized);

        var result = await _api.PutAsync<ChangeMemberAccessRequest, MemberAccessChangeResponse>(
            $"api/organizations/{organizationId:D}/members/{memberUserId:D}/access",
            normalized,
            cancellationToken);

        if (result.UserId != memberUserId || result.IsActive != normalized.IsActive!.Value ||
            result.UnassignedTickets < 0 || result.RevokedInvitations < 0)
        {
            throw UncertainResponse();
        }

        return result;
    }

    public async Task<PagedResponse<OrganizationAccessAuditResponse>> GetAccessHistoryAsync(
        Guid organizationId,
        int page = 1,
        int pageSize = 20,
        Guid? userId = null,
        CancellationToken cancellationToken = default)
    {
        RequireId(organizationId);
        if (userId.HasValue) RequireId(userId.Value);
        Validate(new PaginationQuery { Page = page, PageSize = pageSize });

        var query = $"Page={Number(page)}&PageSize={Number(pageSize)}";
        if (userId.HasValue) query += $"&userId={userId.Value:D}";

        var result = await _api.GetAsync<PagedResponse<OrganizationAccessAuditResponse>>(
            $"api/organizations/{organizationId:D}/members/access-history?{query}",
            cancellationToken);
        CheckPage(result, page, pageSize);

        if (userId.HasValue && result.Items.Any(item => item.TargetUserId != userId.Value))
        {
            throw new InvalidDataException("API zwróciło historię innej osoby.");
        }

        return result;
    }

    public static string BuildQuery(MemberListQuery filters)
    {
        ArgumentNullException.ThrowIfNull(filters);
        var normalized = new MemberListQuery
        {
            Page = filters.Page,
            PageSize = filters.PageSize,
            IsActive = filters.IsActive,
            Role = string.IsNullOrWhiteSpace(filters.Role) ? null : filters.Role.Trim()
        };
        Validate(normalized);

        var query = $"Page={Number(normalized.Page)}&PageSize={Number(normalized.PageSize)}";
        if (normalized.IsActive is bool active)
            query += active ? "&IsActive=true" : "&IsActive=false";
        if (normalized.Role is not null)
            query += "&Role=" + Uri.EscapeDataString(normalized.Role);
        return query;
    }

    private static void CheckPage<T>(PagedResponse<T> result, int page, int pageSize)
    {
        if (result.Items is null || result.Page != page || result.PageSize != pageSize ||
            result.TotalCount < 0 || result.Items.Count > pageSize ||
            result.Items.Any(item => item is null))
        {
            throw new InvalidDataException("API zwróciło nieprawidłową stronę wyników.");
        }
    }

    private static void Validate(object value) =>
        Validator.ValidateObject(value, new ValidationContext(value), validateAllProperties: true);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static void RequireId(Guid value)
    {
        if (value == Guid.Empty)
            throw new ValidationException("Identyfikator nie może być pusty.");
    }

    private static ApiWriteUncertainException UncertainResponse() => new(
        new InvalidDataException("API nie potwierdziło oczekiwanej zmiany członkostwa."));
}
