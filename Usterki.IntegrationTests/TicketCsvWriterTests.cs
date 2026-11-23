using System.Text;
using Microsoft.VisualBasic.FileIO;
using Usterki.Infrastructure.Exports;
using Xunit;

namespace Usterki.IntegrationTests;

public sealed class TicketCsvWriterTests
{
    [Fact]
    public void Write_PreservesPolishTextQuotesAndSeparators()
    {
        var title = "Wyciek; w łazience \"na piętrze\"";

        var content = TicketCsvWriter.Write(
            new[] { CreateRow(title) });

        Assert.True(
            content.AsSpan().StartsWith(
                new byte[] { 0xEF, 0xBB, 0xBF }));

        var fields = ReadFirstDataRow(content);

        Assert.Equal(11, fields.Length);
        Assert.Equal(title, fields[3]);
        Assert.Equal("Łazienka", fields[5]);
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+SUM(A1:A2)")]
    [InlineData("-1+1")]
    [InlineData("@SUM(A1:A2)")]
    [InlineData("  =1+1")]
    [InlineData("\t=1+1")]
    [InlineData("＝1+1")]
    public void Write_NeutralizesFormulaLikeValues(string title)
    {
        var content = TicketCsvWriter.Write(
            new[] { CreateRow(title) });

        var fields = ReadFirstDataRow(content);

        Assert.Equal("tekst: " + title, fields[3]);
    }

    private static TicketExportRow CreateRow(string title)
    {
        return new TicketExportRow(
            Guid.NewGuid(),
            "Budynek A",
            "12",
            title,
            "Opis usterki",
            "Łazienka",
            "Plumbing",
            "New",
            new DateTime(
                2026, 11, 19, 12, 0, 0,
                DateTimeKind.Utc),
            Guid.NewGuid(),
            null);
    }

    private static string[] ReadFirstDataRow(byte[] content)
    {
        var text = Encoding.UTF8
            .GetString(content)
            .TrimStart('\uFEFF');

        using var parser = new TextFieldParser(
            new StringReader(text));

        parser.SetDelimiters(";");
        parser.HasFieldsEnclosedInQuotes = true;
        parser.TrimWhiteSpace = false;

        var header = parser.ReadFields();
        Assert.NotNull(header);

        var fields = parser.ReadFields();
        Assert.NotNull(fields);

        Assert.True(parser.EndOfData);

        return fields!;
    }
}