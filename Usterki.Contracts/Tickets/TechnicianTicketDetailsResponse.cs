using System;
using System.Collections.Generic;
using System.Text;

namespace Usterki.Contracts.Tickets;

public sealed record TechnicianTicketDetailsResponse(
    TicketResponse Ticket,
    string BuildingName,
    string City,
    string PostalCode,
    string Street,
    string BuildingNumber,
    int? Floor,
    IReadOnlyList<string> AllowedStatuses);