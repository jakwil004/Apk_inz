namespace Usterki.Admin.Services;

public static class TicketLabels
{
    public static string Status(string value) => value switch
    {
        "New" => "Nowe",
        "InProgress" => "W realizacji",
        "Resolved" => "Rozwiązane",
        "Closed" => "Zamknięte",
        "Rejected" => "Odrzucone",
        _ => value
    };

    public static string Category(string value) => value switch
    {
        "Plumbing" => "Woda i kanalizacja",
        "Electrical" => "Instalacja elektryczna",
        "Heating" => "Ogrzewanie",
        "Building" => "Budynek i wyposażenie",
        "Other" => "Inne",
        _ => value
    };

    public static IReadOnlyList<string> StatusCodes { get; } =
        Array.AsReadOnly(new[] { "New", "InProgress", "Resolved", "Closed", "Rejected" });

    public static IReadOnlyList<string> CategoryCodes { get; } =
        Array.AsReadOnly(new[] { "Plumbing", "Electrical", "Heating", "Building", "Other" });

    public static IReadOnlyList<string> SuggestedTargets(string current) => current switch
    {
        "New" => new[] { "InProgress", "Rejected" },
        "InProgress" => new[] { "Resolved", "Rejected" },
        "Resolved" => new[] { "InProgress", "Closed" },
        _ => Array.Empty<string>()
    };
}
