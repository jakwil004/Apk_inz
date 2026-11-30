using System.Globalization;

namespace Usterki.Mobile.Services;

public static class TicketDisplay
{
    public static IReadOnlyDictionary<string, string> Statuses { get; } =
        new Dictionary<string, string>
        {
            ["New"] = "Nowe",
            ["InProgress"] = "W realizacji",
            ["Resolved"] = "Rozwiązane",
            ["Closed"] = "Zamknięte",
            ["Rejected"] = "Odrzucone"
        };

    public static IReadOnlyDictionary<string, string> Categories { get; } =
        new Dictionary<string, string>
        {
            ["Plumbing"] = "Instalacja wodna i kanalizacja",
            ["Electrical"] = "Instalacja elektryczna",
            ["Heating"] = "Ogrzewanie",
            ["Building"] = "Elementy budynku i wyposażenie",
            ["Other"] = "Inne"
        };

    public static string Status(string code) =>
        Statuses.TryGetValue(code, out var text) ? text : code;

    public static string Category(string code) =>
        Categories.TryGetValue(code, out var text) ? text : code;

    public static string LocalDate(DateTime utc)
    {
        
        var value = utc.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(utc, DateTimeKind.Utc)
            : utc;

        return value.ToLocalTime().ToString(
            "dd.MM.yyyy HH:mm",
            CultureInfo.GetCultureInfo("pl-PL"));
    }
}