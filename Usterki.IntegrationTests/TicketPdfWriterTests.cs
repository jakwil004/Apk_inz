using QuestPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using Usterki.Infrastructure.Exports;
using Xunit;

namespace Usterki.IntegrationTests;

public sealed class TicketPdfWriterTests
{
    public TicketPdfWriterTests()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    [Fact]
    public void Write_PreservesPolishCharactersAndTicketId()
    {
        var row = CreateRow(
            "Zażółć gęślą jaźń",
            "Uszkodzona instalacja w łazience.");

        var content = TicketPdfWriter.Write(
            CreateReport(new[] { row }));

        using var pdf = PdfDocument.Open(content);

        var text = ExtractText(pdf);

        Assert.True(pdf.NumberOfPages >= 1);
        Assert.Contains("Zażółć gęślą jaźń", text);
        Assert.Contains(row.Id.ToString("D"), text);
        Assert.Contains("Wodno-kanalizacyjna", text);
    }

    [Fact]
    public void Write_EmptyReport_ContainsInformationAboutNoResults()
    {
        var content = TicketPdfWriter.Write(
            CreateReport(Array.Empty<TicketExportRow>()));

        using var pdf = PdfDocument.Open(content);

        Assert.Equal(1, pdf.NumberOfPages);

        Assert.Contains(
            "Brak zgłoszeń",
            ExtractText(pdf));
    }

    [Fact]
    public void Write_LongDescriptions_AreContinuedOnNextPages()
    {
        var description =
            new string('X', 3900) +
            "\nKONIEC OPISU";

        var first = CreateRow("Pierwsza usterka", description);
        var second = CreateRow("Druga usterka", description);

        var content = TicketPdfWriter.Write(
            CreateReport(new[] { first, second }));

        using var pdf = PdfDocument.Open(content);

        var text = ExtractText(pdf);

        Assert.True(pdf.NumberOfPages > 1);
        Assert.Contains(first.Id.ToString("D"), text);
        Assert.Contains(second.Id.ToString("D"), text);

        Assert.Equal(
            2,
            text.Split(
                "KONIEC OPISU",
                StringSplitOptions.None).Length - 1);
    }

    private static TicketPdfReport CreateReport(
        IReadOnlyList<TicketExportRow> rows)
    {
        return new TicketPdfReport(
            Guid.NewGuid(),
            "Organizacja testowa",
            new DateTime(
                2026, 11, 23, 12, 0, 0,
                DateTimeKind.Utc),
            "Brak ograniczeń.",
            rows);
    }

    private static TicketExportRow CreateRow(
        string title,
        string description)
    {
        return new TicketExportRow(
            Guid.NewGuid(),
            "Budynek A",
            "12",
            title,
            description,
            "Łazienka",
            "Plumbing",
            "New",
            new DateTime(
                2026, 11, 23, 10, 0, 0,
                DateTimeKind.Utc),
            Guid.NewGuid(),
            null);
    }

    private static string ExtractText(PdfDocument pdf)
    {
        return string.Join(
            "\n",
            pdf.GetPages().Select(
                page => ContentOrderTextExtractor.GetText(page)));
    }
}