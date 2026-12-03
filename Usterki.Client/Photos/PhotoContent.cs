
namespace Usterki.Client.Photos;

public sealed class PhotoContent
{
    public const int MaxSizeBytes = 10 * 1024 * 1024;

    private static readonly byte[] PngSignature =
        [137, 80, 78, 71, 13, 10, 26, 10];

    public ReadOnlyMemory<byte> Bytes { get; }

    public string ContentType { get; }

    public string FileName { get; }

    private PhotoContent(
        byte[] bytes,
        string contentType,
        string fileName)
    {
        Bytes = bytes;
        ContentType = contentType;
        FileName = fileName;
    }

    public string ToDataUrl()
    {
        return $"data:{ContentType};base64," +
            Convert.ToBase64String(Bytes.Span);
    }

    public static async Task<PhotoContent> ReadAsync(
        Stream source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);

        using var output = new MemoryStream();

        var buffer = new byte[81920];

        while (true)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(),
                cancellationToken);

            if (read == 0)
            {
                break;
            }

            if (output.Length + read > MaxSizeBytes)
            {
                throw new InvalidDataException(
                    "Zdjęcie przekracza limit 10 MiB.");
            }

            output.Write(buffer, 0, read);
        }

        cancellationToken.ThrowIfCancellationRequested();

        var bytes = output.ToArray();

        if (bytes.Length == 0)
        {
            throw new InvalidDataException(
                "Wybrane zdjęcie jest puste.");
        }

        if (bytes.Length >= 3 &&
            bytes[0] == 0xFF &&
            bytes[1] == 0xD8 &&
            bytes[2] == 0xFF)
        {
            return new PhotoContent(
                bytes,
                "image/jpeg",
                "photo.jpg");
        }

        if (bytes.AsSpan().StartsWith(PngSignature))
        {
            return new PhotoContent(
                bytes,
                "image/png",
                "photo.png");
        }

        throw new InvalidDataException(
            "Wybierz zdjęcie w formacie JPEG lub PNG.");
    }
}