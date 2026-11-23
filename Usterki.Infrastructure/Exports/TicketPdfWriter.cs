using System;
using System.Collections.Generic;
using System.Text;
using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Usterki.Infrastructure.Exports;

public static class TicketPdfWriter
{
    public const int MaxRows = 200;

    public static byte[] Write(TicketPdfReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        if (report.Rows.Count > MaxRows)
        {
            throw new ArgumentException(
                $"Raport PDF może zawierać maksymalnie {MaxRows} zgłoszeń.",
                nameof(report));
        }

        return Document.Create(document =>
        {
            document.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);

                page.DefaultTextStyle(style => style
                    .FontFamily("Lato")
                    .FontSize(10)
                    .BreakAnywhere());

                page.Header()
                    .PaddingBottom(12)
                    .Column(header =>
                    {
                        header.Spacing(3);

                        header.Item()
                            .Text("USTERKI — RAPORT ZGŁOSZEŃ")
                            .FontSize(18)
                            .SemiBold()
                            .FontColor(Colors.Blue.Darken2);

                        header.Item()
                            .Text(report.OrganizationName)
                            .FontSize(11);

                        header.Item()
                            .Text($"Id raportu: {report.ReportId:D}")
                            .FontSize(8)
                            .FontColor(Colors.Grey.Darken1);
                    });

                page.Content().Column(content =>
                {
                    content.Spacing(6);

                    content.Item().Text(
                        $"Wygenerowano: {FormatDate(report.GeneratedAtUtc)}");

                    content.Item().Text(
                        $"Liczba zgłoszeń: {report.Rows.Count}");

                    content.Item()
                        .Text($"Filtry: {report.FilterDescription}")
                        .FontSize(9);

                    content.Item()
                        .PaddingVertical(6)
                        .LineHorizontal(1)
                        .LineColor(Colors.Grey.Lighten2);

                    if (report.Rows.Count == 0)
                    {
                        content.Item().Text(
                            "Brak zgłoszeń spełniających wybrane filtry.");
                    }

                    for (var index = 0; index < report.Rows.Count; index++)
                    {
                        var row = report.Rows[index];
                        var number = index + 1;

                        content.Item()
                            .PaddingTop(10)
                            .EnsureSpace(100)
                            .Column(ticket =>
                            {
                                ticket.Spacing(4);

                                ticket.Item()
                                    .Text($"{number}. {row.Title}")
                                    .FontSize(12)
                                    .SemiBold();

                                ticket.Item()
                                    .Text($"Id zgłoszenia: {row.Id:D}")
                                    .FontSize(8)
                                    .FontColor(Colors.Grey.Darken1);

                                ticket.Item().Text(
                                    $"Budynek: {row.BuildingName} | " +
                                    $"Mieszkanie: {row.UnitNumber}");

                                ticket.Item().Text(
                                    $"Kategoria: {CategoryName(row.Category)} | " +
                                    $"Status: {StatusName(row.Status)}");

                                ticket.Item().Text(
                                    $"Utworzono: {FormatDate(row.CreatedAtUtc)}");

                                ticket.Item().Text(
                                    $"Lokalizacja: {row.LocationDetails}");

                                ticket.Item()
                                    .Text($"Id zgłaszającego: {row.ReporterId:D}")
                                    .FontSize(8);

                                ticket.Item()
                                    .Text(
                                        row.AssignedTechnicianId.HasValue
                                            ? $"Id serwisanta: {row.AssignedTechnicianId.Value:D}"
                                            : "Serwisant: nieprzydzielony")
                                    .FontSize(8);

                                ticket.Item()
                                    .PaddingTop(4)
                                    .Text("Opis")
                                    .SemiBold();

                                ticket.Item().Text(row.Description);

                                ticket.Item()
                                    .PaddingTop(8)
                                    .LineHorizontal(0.5f)
                                    .LineColor(Colors.Grey.Lighten2);
                            });
                    }
                });

                page.Footer()
                    .PaddingTop(10)
                    .AlignCenter()
                    .Text(text =>
                    {
                        text.Span("Strona ");
                        text.CurrentPageNumber();
                        text.Span(" z ");
                        text.TotalPages();
                    });
            });
        }).GeneratePdf();
    }

    public static string StatusName(string value)
    {
        return value switch
        {
            "New" => "Nowe",
            "InProgress" => "W realizacji",
            "Resolved" => "Rozwiązane",
            "Closed" => "Zamknięte",
            "Rejected" => "Odrzucone",
            _ => value
        };
    }

    public static string CategoryName(string value)
    {
        return value switch
        {
            "Plumbing" => "Wodno-kanalizacyjna",
            "Electrical" => "Elektryczna",
            "Heating" => "Ogrzewanie",
            "Building" => "Budowlana",
            "Other" => "Inna",
            _ => value
        };
    }

    private static string FormatDate(DateTime value)
    {
        return value.ToString(
            "yyyy-MM-dd HH:mm:ss 'UTC'",
            CultureInfo.InvariantCulture);
    }
}