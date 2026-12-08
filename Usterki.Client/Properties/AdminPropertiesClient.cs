using System.ComponentModel.DataAnnotations;
using Usterki.Contracts.Organizations;
using Usterki.Contracts.Properties;
using Usterki.Contracts.Residents;

namespace Usterki.Client.Properties;

public sealed class AdminPropertiesClient
{
    private readonly ApiClient _api;

    public AdminPropertiesClient(ApiClient api) => _api = api;

    public Task<CreatedOrganizationResponse> CreateOrganizationAsync(
        CreateOwnedOrganizationRequest request, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = new CreateOwnedOrganizationRequest
        {
            Name = request.Name?.Trim() ?? string.Empty
        };
        Validate(body);
        return _api.PostAsync<CreateOwnedOrganizationRequest, CreatedOrganizationResponse>(
            "api/me/organizations", body, token);
    }

    public Task<PagedResponse<BuildingResponse>> GetBuildingsAsync(
        Guid organizationId, int page = 1, int pageSize = 10,
        CancellationToken token = default)
    {
        var path = BuildingsPath(organizationId) + PageQuery(page, pageSize);
        return _api.GetAsync<PagedResponse<BuildingResponse>>(path, token);
    }

    public Task<BuildingResponse> GetBuildingAsync(
        Guid organizationId, Guid buildingId, CancellationToken token = default)
    {
        RequireId(buildingId);
        return _api.GetAsync<BuildingResponse>(
            $"{BuildingsPath(organizationId)}/{buildingId:D}", token);
    }

    public Task<BuildingResponse> CreateBuildingAsync(
        Guid organizationId, CreateBuildingRequest request,
        CancellationToken token = default)
    {
        var path = BuildingsPath(organizationId);
        ArgumentNullException.ThrowIfNull(request);
        var body = new CreateBuildingRequest
        {
            Name = request.Name?.Trim() ?? string.Empty,
            City = request.City?.Trim() ?? string.Empty,
            PostalCode = request.PostalCode?.Trim() ?? string.Empty,
            Street = request.Street?.Trim() ?? string.Empty,
            BuildingNumber = request.BuildingNumber?.Trim() ?? string.Empty
        };
        Validate(body);
        return _api.PostAsync<CreateBuildingRequest, BuildingResponse>(path, body, token);
    }

    public Task<PagedResponse<UnitResponse>> GetUnitsAsync(
        Guid organizationId, Guid buildingId, int page = 1, int pageSize = 10,
        CancellationToken token = default)
    {
        var path = UnitsPath(organizationId, buildingId) + PageQuery(page, pageSize);
        return _api.GetAsync<PagedResponse<UnitResponse>>(path, token);
    }

    public Task<UnitResponse> GetUnitAsync(
        Guid organizationId, Guid buildingId, Guid unitId,
        CancellationToken token = default)
    {
        RequireId(unitId);
        return _api.GetAsync<UnitResponse>(
            $"{UnitsPath(organizationId, buildingId)}/{unitId:D}", token);
    }

    public Task<UnitResponse> CreateUnitAsync(
        Guid organizationId, Guid buildingId, CreateUnitRequest request,
        CancellationToken token = default)
    {
        var path = UnitsPath(organizationId, buildingId);
        ArgumentNullException.ThrowIfNull(request);
        var body = new CreateUnitRequest
        {
            Number = request.Number?.Trim() ?? string.Empty,
            Floor = request.Floor
        };
        Validate(body);
        return _api.PostAsync<CreateUnitRequest, UnitResponse>(path, body, token);
    }

    public Task<ResidentInvitationResponse> InviteResidentAsync(
        Guid organizationId, Guid buildingId, Guid unitId,
        CreateResidentInvitationRequest request, CancellationToken token = default)
    {
        RequireId(unitId);
        var path = $"{UnitsPath(organizationId, buildingId)}/{unitId:D}/invitations";
        ArgumentNullException.ThrowIfNull(request);
        var body = new CreateResidentInvitationRequest
        {
            Email = request.Email?.Trim() ?? string.Empty
        };
        Validate(body);
        return _api.PostAsync<CreateResidentInvitationRequest, ResidentInvitationResponse>(
            path, body, token);
    }

    public Task RevokeInvitationAsync(
        Guid organizationId, Guid invitationId, CancellationToken token = default)
    {
        RequireId(organizationId);
        RequireId(invitationId);
        return _api.DeleteAsync(
            $"api/organizations/{organizationId:D}/invitations/{invitationId:D}", token);
    }

    private static string BuildingsPath(Guid organizationId)
    {
        RequireId(organizationId);
        return $"api/organizations/{organizationId:D}/buildings";
    }

    private static string UnitsPath(Guid organizationId, Guid buildingId)
    {
        RequireId(buildingId);
        return $"{BuildingsPath(organizationId)}/{buildingId:D}/units";
    }

    private static string PageQuery(int page, int pageSize)
    {
        Validate(new PaginationQuery { Page = page, PageSize = pageSize });
        return FormattableString.Invariant($"?Page={page}&PageSize={pageSize}");
    }

    private static void RequireId(Guid id)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Identyfikator nie może być pusty.", nameof(id));
    }

    private static void Validate(object value) => Validator.ValidateObject(
        value, new ValidationContext(value), validateAllProperties: true);
}
