using System.Text;
using Usterki.Client.Photos;
using Xunit;

namespace Usterki.Client.Tests;

public sealed class PhotoContentTests
{
    //obraz 1x1 pixel PNG, base64
    private static readonly byte[] Png =
        Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJ" +
            "AAAADUlEQVR4nGP4z8DwHwAFAAH/iZk9HQAAAABJRU5ErkJggg==");

    [Fact]
    public async Task ReadAsync_ReadsPngWithoutChangingBytes()
    {
        using var stream = new MemoryStream(Png);

        var photo = await PhotoContent.ReadAsync(stream);

        Assert.Equal("image/png", photo.ContentType);
        Assert.Equal("photo.png", photo.FileName);
        Assert.Equal(Png, photo.Bytes.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>")]
    public async Task ReadAsync_RejectsUnsupportedContent(
        string content)
    {
        using var stream = new MemoryStream(
            Encoding.UTF8.GetBytes(content));

        await Assert.ThrowsAsync<InvalidDataException>(
            () => PhotoContent.ReadAsync(stream));
    }

    [Fact]
    public async Task ReadAsync_EnforcesLimitForNonSeekableStream()
    {
        var bytes = new byte[PhotoContent.MaxSizeBytes + 1];

        Png.CopyTo(bytes, 0);

        using var stream = new NonSeekableStream(bytes);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => PhotoContent.ReadAsync(stream));
    }

    private sealed class NonSeekableStream : MemoryStream
    {
        public NonSeekableStream(byte[] bytes)
            : base(bytes, writable: false)
        {
        }

        public override bool CanSeek => false;

        public override long Length =>
            throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override long Seek(
            long offset,
            SeekOrigin origin)
        {
            throw new NotSupportedException();
        }
    }
}