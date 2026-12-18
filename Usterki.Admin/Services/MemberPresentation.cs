using Usterki.Contracts.Members;

namespace Usterki.Admin.Services;

public static class MemberPresentation
{
    public static IReadOnlyList<string> Roles { get; } =
        Array.AsReadOnly(new[] { "Owner", "Manager", "Resident", "Technician" });

    public static string Role(string value) => value switch
    {
        "Owner" => "Właściciel",
        "Manager" => "Zarządca",
        "Resident" => "Mieszkaniec",
        "Technician" => "Serwisant",
        _ => value
    };


    public static bool CanChangeAccess(
        string? actorRole,
        Guid actorId,
        OrganizationMemberResponse member)
    {
        if (actorId == Guid.Empty || member.UserId == actorId || member.Role == "Owner")
            return false;

        if (actorRole is not ("Owner" or "Manager"))
            return false;

        if (actorRole == "Manager" && member.Role is not ("Resident" or "Technician"))
            return false;

        return member.IsActive || member.IsAccountActive;
    }

    public static string Access(bool value) => value ? "Aktywny" : "Zawieszony";

    public static string AuditAction(OrganizationAccessAuditResponse item) =>
        item.PreviousIsActive is null
            ? "Dodano członkostwo"
            : item.IsActive ? "Przywrócono dostęp" : "Zawieszono dostęp";
}
