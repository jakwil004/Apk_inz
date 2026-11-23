using System.ComponentModel.DataAnnotations;

namespace Usterki.Contracts.Tickets;

public sealed class TicketListQuery : TicketFilterQuery
{
    [Range(1, 1_000_000)]
    public int Page { get; set; } = 1;

    [Range(1, 100)]
    public int PageSize { get; set; } = 20;
}