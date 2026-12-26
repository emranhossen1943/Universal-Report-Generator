using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace ReportEngine;

/// <summary>An image ready to be placed in a document.</summary>
public sealed record ImageData(string ContentType, byte[] Bytes)
{
    public string ToDataUri() => $"data:{ContentType};base64,{Convert.ToBase64String(Bytes)}";
}

public sealed record ImageInfo(string ContentType, int Width, int Height);

/// <summary>
/// Recognises the image formats the platform accepts by their content, never by a file name or a declared type.
/// PNG and JPEG only: both are passive pixel formats. SVG is left out because it can carry scripts and links.
/// </summary>
public static partial class ImageInspector
{
    /// <summary>Largest image accepted, as an upload or inline in data.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>Largest width or height accepted, in pixels.</summary>
    public const int MaxDimension = 10_000;

    static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [GeneratedRegex(@"^data:image/(?:png|jpeg);base64,([A-Za-z0-9+/]+={0,2})$")]
    private static partial Regex InlineImage();

    /// <summary>The format and pixel size of <paramref name="bytes"/>, or null when it is not a PNG or JPEG this platform accepts.</summary>
    public static ImageInfo? Inspect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxBytes) return null;
        var info = bytes.Length >= 24 && bytes[..8].SequenceEqual(PngSignature) ? Png(bytes)
            : bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF ? Jpeg(bytes)
            : null;
        return info is { Width: > 0 and <= MaxDimension, Height: > 0 and <= MaxDimension } ? info : null;
    }

    /// <summary>Decodes an inline image such as "data:image/png;base64,...". Returns null for anything else, including addresses.</summary>
    public static ImageData? FromDataUri(string value)
    {
        // Four base64 characters carry three bytes, so anything longer than this cannot fit the limit.
        if (value.Length > MaxBytes / 3 * 4 + 64) return null;
        var match = InlineImage().Match(value);
        if (!match.Success) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(match.Groups[1].Value); }
        catch (FormatException) { return null; }
        // The declared type is ignored: what the bytes are decides.
        return Inspect(bytes) is { } info ? new ImageData(info.ContentType, bytes) : null;
    }

    static ImageInfo? Png(ReadOnlySpan<byte> bytes)
    {
        // The IHDR chunk must come first: length, "IHDR", width, height.
        if (!bytes.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
        return new ImageInfo("image/png", BinaryPrimitives.ReadInt32BigEndian(bytes[16..]), BinaryPrimitives.ReadInt32BigEndian(bytes[20..]));
    }

    static ImageInfo? Jpeg(ReadOnlySpan<byte> bytes)
    {
        // Walk the segments until a start-of-frame marker, which holds the size.
        int position = 2;
        while (position + 9 < bytes.Length)
        {
            if (bytes[position] != 0xFF) return null;
            byte marker = bytes[position + 1];
            if (marker == 0xFF) { position++; continue; }                       // fill byte
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { position += 2; continue; }   // markers with no length
            int length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 2)..]);
            if (length < 2) return null;
            bool startOfFrame = marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);
            if (startOfFrame)
            {
                int height = BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 5)..]);
                int width = BinaryPrimitives.ReadUInt16BigEndian(bytes[(position + 7)..]);
                return new ImageInfo("image/jpeg", width, height);
            }
            position += 2 + length;
        }
        return null;
    }
}
