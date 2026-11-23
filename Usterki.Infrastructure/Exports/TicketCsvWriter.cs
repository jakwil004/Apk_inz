using System;
using System.Collections.Generic;
using System.Text;
using System.Globalization;

namespace Usterki.Infrastructure.Exports;

public static class TicketCsvWriter
{
    public static byte[] Write(
        IReadOnlyList<TicketExportRow> rows)
    {
        using var stream = new MemoryStream();

        using (var writer = new StreamWriter(
            stream,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true),
            bufferSize: 4096,
            leaveOpen: true))
        {
            writer.NewLine = "\r\n";

            WriteRow(
                writer,
                "Id",
                "Budynek",
                "Mieszkanie",
                "Tytuł",
                "Opis",
                "Lokalizacja",
                "Kategoria",
                "Status",
                "Utworzono UTC",
                "Id zgłaszającego",
                "Id serwisanta");

            foreach (var row in rows)
            {
                WriteRow(
                    writer,
                    row.Id.ToString("D"),
                    row.BuildingName,
                    row.UnitNumber,
                    row.Title,
                    row.Description,
                    row.LocationDetails,
                    row.Category,
                    row.Status,
                    row.CreatedAtUtc.ToString(
                        "O",
                        CultureInfo.InvariantCulture),
                    row.ReporterId.ToString("D"),
                    row.AssignedTechnicianId?.ToString("D")
                        ?? string.Empty);
            }
        }

        return stream.ToArray();
    }

    private static void WriteRow(
        TextWriter writer,
        params string[] values)
    {
        writer.WriteLine(
            string.Join(";", values.Select(EscapeCell)));
    }

    private static string EscapeCell(string value)
    {
        if (NeedsTextPrefix(value))
        {
            value = "tekst: " + value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static bool NeedsTextPrefix(string value)
    {
        if (value.Length == 0)
        {
            return false;
        }

        var index = 0;

        //Zabezpieczenie przed wstawianiem znaków białych lub komend
        
        while (index < value.Length &&
               (
                   char.IsWhiteSpace(value[index]) ||
                   char.IsControl(value[index]) ||
                   char.GetUnicodeCategory(value[index]) ==
                       UnicodeCategory.Format
               ))
        {
            index++;
        }

        if (index < value.Length &&
            "=+-@＝＋－＠'".Contains(value[index]))
        {
            return true;
        }

        return char.IsControl(value[0]) ||
               char.GetUnicodeCategory(value[0]) ==
                   UnicodeCategory.Format;
    }
}