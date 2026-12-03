using Usterki.Domain.Enums;

namespace Usterki.Domain.Rules;

public static class TechnicianTicketStatusRules
{
    public static bool CanChange(
        TicketStatus current,
        TicketStatus target)
    {
        var allowedForTechnician = (current, target) switch
        {
            (TicketStatus.New, TicketStatus.InProgress) => true,
            (TicketStatus.InProgress, TicketStatus.Resolved) => true,

            _ => false
        };

        return allowedForTechnician &&
            TicketStatusRules.CanChange(current, target);
    }

    public static IReadOnlyList<TicketStatus> GetAllowedTargets(
        TicketStatus current)
    {
        return Enum.GetValues<TicketStatus>()
            .Where(target => CanChange(current, target))
            .ToArray();
    }
}