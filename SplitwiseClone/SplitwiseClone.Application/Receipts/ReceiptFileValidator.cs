using System.Text;
using SplitwiseClone.Domain;

namespace SplitwiseClone.Application.Receipts;

public sealed class ReceiptFileValidator
{
    public const long DefaultMaxBytes = 5 * 1024 * 1024;
    private const int MaxFileNameLength = 120;

    public ValidatedReceiptFile ValidateAndSanitize(
        Stream? content,
        long? declaredLength,
        string? rawFileName,
        long maxBytes = DefaultMaxBytes)
    {
        if (content is null) throw new BadRequestException("Receipt file is required.");
        if (declaredLength is <= 0) throw new BadRequestException("Receipt file must not be empty.");
        if (declaredLength > maxBytes) throw new BadRequestException($"Receipt file exceeds {maxBytes} bytes.");

        if (content.CanSeek)
        {
            content.Position = 0;
            if (content.Length <= 0) throw new BadRequestException("Receipt file must not be empty.");
            if (content.Length > maxBytes) throw new BadRequestException($"Receipt file exceeds {maxBytes} bytes.");
        }

        var header = new byte[12];
        var bytesRead = ReadExactPrefix(content, header);
        if (bytesRead == 0) throw new BadRequestException("Receipt file must not be empty.");

        var (contentType, extension) = DetectFormatByMagicBytes(header.AsSpan(0, bytesRead));
        if (!content.CanSeek && CountRemainingBytes(content, bytesRead, maxBytes) > maxBytes)
            throw new BadRequestException($"Receipt file exceeds {maxBytes} bytes.");
        if (content.CanSeek) content.Position = 0;

        var sanitizedName = SanitizeFileName(rawFileName, extension);
        var actualSize = content.CanSeek ? content.Length : declaredLength ?? bytesRead;
        return new ValidatedReceiptFile(contentType, extension, sanitizedName, actualSize);
    }

    private static int ReadExactPrefix(Stream stream, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = stream.Read(buffer, total, buffer.Length - total);
            if (read <= 0) break;
            total += read;
        }
        return total;
    }

    private static long CountRemainingBytes(Stream stream, int alreadyRead, long maxBytes)
    {
        var chunk = new byte[8192];
        long total = alreadyRead;
        while (true)
        {
            var read = stream.Read(chunk, 0, chunk.Length);
            if (read <= 0) break;
            total += read;
            if (total > maxBytes) return total;
        }
        return total;
    }

    private static (string ContentType, string Extension) DetectFormatByMagicBytes(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
            return ("image/jpeg", ".jpg");

        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 &&
            b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A)
            return ("image/png", ".png");

        if (b.Length >= 12 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
            b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50)
            return ("image/webp", ".webp");

        throw new BadRequestException("Unsupported or invalid image format. Only JPEG, PNG, and WebP are allowed.");
    }

    internal static string SanitizeFileName(string? rawFileName, string fallbackExtension)
    {
        var baseName = string.IsNullOrWhiteSpace(rawFileName)
            ? $"receipt{fallbackExtension}"
            : Path.GetFileName(rawFileName.Replace('\\', '/'));

        if (string.IsNullOrWhiteSpace(baseName))
            baseName = $"receipt{fallbackExtension}";

        var sb = new StringBuilder(baseName.Length);
        foreach (var ch in baseName)
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_') sb.Append(ch);
            else if (char.IsWhiteSpace(ch)) sb.Append('_');
        }

        var cleaned = sb.ToString().Trim('.');
        if (string.IsNullOrWhiteSpace(cleaned))
            cleaned = $"receipt{fallbackExtension}";

        if (!cleaned.EndsWith(fallbackExtension, StringComparison.OrdinalIgnoreCase))
        {
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            cleaned = $"{(string.IsNullOrWhiteSpace(stem) ? "receipt" : stem)}{fallbackExtension}";
        }

        if (cleaned.Length > MaxFileNameLength)
        {
            var ext = Path.GetExtension(cleaned);
            var stemMax = Math.Max(1, MaxFileNameLength - ext.Length);
            var stem = Path.GetFileNameWithoutExtension(cleaned);
            cleaned = $"{stem[..Math.Min(stem.Length, stemMax)]}{ext}";
        }

        return cleaned;
    }
}