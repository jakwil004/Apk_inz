using System.Net;
using System.Text.Json;

namespace Usterki.Client.Exports;

public sealed class TicketExportRejectedException : Exception
{
    public string? Code { get; }
    public HttpStatusCode StatusCode => HttpStatusCode.UnprocessableEntity;

    private TicketExportRejectedException(string? code) : base(code switch
    {
        "export_limit_exceeded" => "Przekroczono limit liczby zgłoszeń dla wybranego formatu. " +
                                   "Zawęź filtry; przy eksporcie PDF możesz też wybrać CSV.",
        "pdf_rendering_failed" => "Nie udało się przygotować PDF dla treści raportu. " +
                                  "Pobierz CSV; obsługa użytych znaków wymaga sprawdzenia czcionek PDF.",
        _ => "API odrzuciło eksport. Zawęź filtry lub wybierz drugi format."
    }) => Code = code;

    internal static async Task ThrowIfRejectedAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode != HttpStatusCode.UnprocessableEntity)
            return;

        const int maxErrorBytes = 16 * 1024;
        string? code = null;
        if (response.Content.Headers.ContentLength is not > maxErrorBytes)
        {
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (buffer.Length <= maxErrorBytes)
            {
                var allowed = (int)Math.Min(chunk.Length, maxErrorBytes - buffer.Length + 1);
                var read = await source.ReadAsync(chunk.AsMemory(0, allowed), cancellationToken);
                if (read == 0) break;
                buffer.Write(chunk, 0, read);
            }
            if (buffer.Length <= maxErrorBytes)
            {
                try
                {
                    using var document = JsonDocument.Parse(buffer.ToArray());
                    if (document.RootElement.ValueKind == JsonValueKind.Object &&
                        document.RootElement.TryGetProperty("code", out var value) &&
                        value.ValueKind == JsonValueKind.String)
                    {
                        code = value.GetString();
                    }
                }
                catch (JsonException)
                {
                   
                }
            }
        }

        throw new TicketExportRejectedException(code);
    }
}
