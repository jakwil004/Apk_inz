namespace Usterki.Contracts.Tickets;

public sealed record TicketAssigneeOptionResponse(Guid UserId, string Name, string Email);
