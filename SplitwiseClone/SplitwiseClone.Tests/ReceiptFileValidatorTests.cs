using System.Text;
using SplitwiseClone.Application.Receipts;
using SplitwiseClone.Domain;

namespace SplitwiseClone.Tests;

public sealed class ReceiptFileValidatorTests
{
    private readonly ReceiptFileValidator _validator = new();

    [Fact]
    public void ValidateAndSanitize_ValidJpeg_ReturnsJpegMetadataAndSanitizedName()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, .. Encoding.ASCII.GetBytes("JFIF")];
        using var stream = new MemoryStream(jpeg);

        var result = _validator.ValidateAndSanitize(stream, jpeg.Length, "  my receipt (1).jpg ");

        Assert.Equal("image/jpeg", result.CanonicalContentType);
        Assert.Equal(".jpg", result.Extension);
        Assert.Equal(jpeg.Length, result.SizeBytes);
        Assert.EndsWith(".jpg", result.SanitizedFileName);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public void ValidateAndSanitize_ValidPng_ReturnsPngMetadata()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
        using var stream = new MemoryStream(png);

        var result = _validator.ValidateAndSanitize(stream, png.Length, "check.png");

        Assert.Equal("image/png", result.CanonicalContentType);
        Assert.Equal(".png", result.Extension);
        Assert.Equal("check.png", result.SanitizedFileName);
    }

    [Fact]
    public void ValidateAndSanitize_ValidWebp_ReturnsWebpMetadata()
    {
        byte[] webp =
        [
            0x52, 0x49, 0x46, 0x46,
            0x24, 0x00, 0x00, 0x00,
            0x57, 0x45, 0x42, 0x50
        ];
        using var stream = new MemoryStream(webp);

        var result = _validator.ValidateAndSanitize(stream, webp.Length, "scan.webp");

        Assert.Equal("image/webp", result.CanonicalContentType);
        Assert.Equal(".webp", result.Extension);
        Assert.Equal("scan.webp", result.SanitizedFileName);
    }

    [Fact]
    public void ValidateAndSanitize_ExceedsMaxBytes_ThrowsBadRequestException()
    {
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0];
        using var stream = new MemoryStream(jpeg);
        long overLimit = ReceiptFileValidator.DefaultMaxBytes + 1;

        Assert.Throws<BadRequestException>(() =>
            _validator.ValidateAndSanitize(stream, overLimit, "big.jpg"));
    }

    [Fact]
    public void ValidateAndSanitize_InvalidMagicBytes_ThrowsBadRequestException()
    {
        byte[] fakeJpeg = Encoding.UTF8.GetBytes("not an image file at all");
        using var stream = new MemoryStream(fakeJpeg);

        Assert.Throws<BadRequestException>(() =>
            _validator.ValidateAndSanitize(stream, fakeJpeg.Length, "evil.jpg"));
    }

    [Fact]
    public void ValidateAndSanitize_EmptyStream_ThrowsBadRequestException()
    {
        using var stream = new MemoryStream([]);

        Assert.Throws<BadRequestException>(() =>
            _validator.ValidateAndSanitize(stream, 0, "empty.png"));
    }
}