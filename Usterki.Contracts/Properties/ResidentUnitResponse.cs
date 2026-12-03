using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Contracts.Properties;

public sealed record ResidentUnitResponse(
    Guid UnitId,
    Guid BuildingId,
    Guid OrganizationId,
    string OrganizationName,
    string BuildingName,
    string City,
    string Street,
    string BuildingNumber,
    string UnitNumber);