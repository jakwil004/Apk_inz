using System.Buffers;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Usterki.Client.Exports;

public enum TicketExportFormat
{
    Csv,
    Pdf
}

public sealed class ExportFileContent
{
    public const int MaxSizeBytes = 25 * 1024 * 1024;
    private readonly byte[] _bytes;

    public string ContentType { get; }
    public string FileName { get; }
    public int Length => _bytes.Length;

    private ExportFileContent(byte[] bytes, string contentType, string fileName)
    {
        _bytes = bytes;
        ContentType = contentType;
        FileName = fileName;
    }

    public Stream OpenRead() => new MemoryStream(_bytes, writable: false);

    public static string MediaType(TicketExportFormat format) => format switch
    {
        TicketExportFormat.Csv => "text/csv",
        TicketExportFormat.Pdf => "application/pdf",
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public static async Task<ExportFileContent> ReadAsync(
        HttpResponseMessage response,
        TicketExportFormat format,
        CancellationToken cancellationToken = default,
        int maxBytes = MaxSizeBytes)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (maxBytes < 1 || maxBytes > MaxSizeBytes)
            throw new ArgumentOutOfRangeException(nameof(maxBytes));

        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException("API nie zwróciło kompletnego pliku eksportu.");

        var expectedType = MediaType(format);
        var actualType = response.Content.Headers.ContentType?.MediaType;
        if (!string.Equals(actualType, expectedType, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("API nie zwróciło pliku w wybranym formacie.");

        var declaredLength = response.Content.Headers.ContentLength;
        if (declaredLength > maxBytes)
            throw new InvalidDataException("Eksport przekracza limit rozmiaru pobieranego pliku. Zawęź filtry.");

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            while (true)
            {
                var allowed = (int)Math.Min(chunk.Length, maxBytes - buffer.Length + 1);
                var read = await source.ReadAsync(chunk.AsMemory(0, allowed), cancellationToken);
                if (read == 0) break;
                if (buffer.Length + read > maxBytes)
                    throw new InvalidDataException("Eksport przekracza limit rozmiaru pobieranego pliku. Zawęź filtry.");
                buffer.Write(chunk, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk, clearArray: true);
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.Length == 0 || declaredLength.HasValue && buffer.Length != declaredLength.Value)
            throw new InvalidDataException("Nie pobrano kompletnego pliku eksportu.");

        var bytes = buffer.ToArray();
        if (format == TicketExportFormat.Pdf &&
            (bytes.Length < 5 || bytes[0] != '%' || bytes[1] != 'P' ||
             bytes[2] != 'D' || bytes[3] != 'F' || bytes[4] != '-'))
        {
            throw new InvalidDataException("Odpowiedź nie zawiera nagłówka pliku PDF.");
        }

        var fileName = GetFileName(response, format);
        return new ExportFileContent(bytes, expectedType, fileName);
    }

    private static string GetFileName(HttpResponseMessage response, TicketExportFormat format)
    {
        var extension = format == TicketExportFormat.Csv ? "csv" : "pdf";
        var disposition = response.Content.Headers.ContentDisposition;
        var candidate = disposition?.FileNameStar ?? disposition?.FileName;
        if (candidate is { Length: <= 120 })
        {
            candidate = candidate.Trim('"');
            var pattern = @"\Austerki-[0-9]{8}-[0-9]{6}-[0-9a-fA-F]{32}\." + extension + @"\z";
            if (Regex.IsMatch(candidate, pattern, RegexOptions.CultureInvariant))
                return candidate;
        }

        return "usterki-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) +
               "." + extension;
    }
}
