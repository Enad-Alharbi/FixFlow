namespace FixFlow.Api.Features.Attachments;

/// <summary>
/// D31: the allowed types, recognised by their first bytes ("magic bytes"). The client's file name and declared
/// content type are never trusted: a renamed .exe is still refused.
/// </summary>
public static class FileTypes
{
    /// <summary>How many leading bytes <see cref="Detect"/> needs.</summary>
    public const int HeaderLength = 12;

    /// <summary>The content type, or null when the file is none of JPEG, PNG, WebP or PDF.</summary>
    public static string? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return "image/png";
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (header.StartsWith("%PDF-"u8)) return "application/pdf";
        return null;
    }
}
