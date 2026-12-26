using System.IO.Compression;

namespace Phase0;

/// <summary>One font used by the proof of concept: a CSS family name and the file it comes from.</summary>
public sealed record FontFile(string Css, string Family, string Path, string FileName, bool Bold = false);

/// <summary>
/// Fonts are read from this machine at run time and are never copied into the repository.
/// A real font registry would hold one copy per tenant and serve the same file to designer and engine.
/// </summary>
public static class Fonts
{
    static readonly string Win = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    static readonly string User = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");

    public static readonly FontFile Latin = new("PocLatin", "Arial", System.IO.Path.Combine(Win, "arial.ttf"), "latin.ttf");
    public static readonly FontFile LatinBold = new("PocLatin", "Arial", System.IO.Path.Combine(Win, "arialbd.ttf"), "latin-bold.ttf", Bold: true);
    public static readonly FontFile Bengali = new("PocBengali", "Kalpurush", System.IO.Path.Combine(Win, "kalpurush.ttf"), "bengali.ttf");
    public static readonly FontFile LegacyFree = new("PocLegacyFree", "Kalpurush ANSI", System.IO.Path.Combine(Win, "kalpurush ANSI.ttf"), "legacy-free.ttf");
    public static readonly FontFile Legacy = new("PocLegacy", "SutonnyMJ", System.IO.Path.Combine(User, "SutonnyMJ Regular.ttf"), "legacy.ttf");

    public static IEnumerable<FontFile> All => new[] { Latin, LatinBold, Bengali, LegacyFree, Legacy }.Where(f => File.Exists(f.Path));

    public static bool Has(FontFile f) => File.Exists(f.Path);

    /// <summary>@font-face rules for every font that exists on this machine. Files are referenced by bare name.</summary>
    public static string FontFaceCss() => string.Join("\n", All.Select(f =>
        $"@font-face {{ font-family: '{f.Css}'; src: url('{f.FileName}') format('truetype'); font-weight: {(f.Bold ? 700 : 400)}; }}"));

    public static Dictionary<string, byte[]> AsAssets() => All.ToDictionary(f => f.FileName, f => File.ReadAllBytes(f.Path));
}

public static class Assets
{
    /// <summary>A plain SVG mark standing in for an organisation logo.</summary>
    public const string LogoSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 100'><circle cx='50' cy='50' r='46' fill='none' stroke='#1f3a5f' stroke-width='6'/>" +
        "<path d='M28 66 L50 26 L72 66 Z' fill='#1f3a5f'/><rect x='44' y='52' width='12' height='14' fill='#ffffff'/></svg>";

    /// <summary>A hand-drawn-looking stroke standing in for a signature.</summary>
    public const string SignatureSvg =
        "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 200 60'><path d='M6 44 C 22 6, 34 6, 40 38 S 58 54, 70 22 S 92 8, 100 36 S 124 52, 140 24 S 170 14, 194 40' " +
        "fill='none' stroke='#1b1b1b' stroke-width='3' stroke-linecap='round'/></svg>";

    static byte[]? _photo;

    /// <summary>A generated raster image standing in for a passport photo (PNG, 300 x 360).</summary>
    public static byte[] PhotoPng => _photo ??= MakePng(300, 360, (x, y) =>
    {
        // Soft background gradient with a simple head-and-shoulders silhouette.
        double dx = x - 150, dyHead = y - 130, dyBody = y - 380;
        bool head = dx * dx / (62.0 * 62) + dyHead * dyHead / (74.0 * 74) <= 1;
        bool body = dx * dx / (130.0 * 130) + dyBody * dyBody / (150.0 * 150) <= 1;
        if (head || body) return (70, 86, 110);
        byte shade = (byte)(200 + 40 * y / 360);
        return (shade, (byte)(shade + 6 > 255 ? 255 : shade + 6), 255);
    });

    public static string PhotoDataUri => "data:image/png;base64," + Convert.ToBase64String(PhotoPng);
    public static string SvgDataUri(string svg) => "data:image/svg+xml;base64," + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));

    /// <summary>Minimal PNG writer (8-bit RGB, no interlace) so the proof of concept needs no imaging package.</summary>
    static byte[] MakePng(int w, int h, Func<int, int, (byte r, byte g, byte b)> pixel)
    {
        using var raw = new MemoryStream();
        for (int y = 0; y < h; y++)
        {
            raw.WriteByte(0); // filter type: none
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = pixel(x, y);
                raw.WriteByte(r); raw.WriteByte(g); raw.WriteByte(b);
            }
        }

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            z.Write(raw.GetBuffer(), 0, (int)raw.Length);

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, w); WriteBigEndian(ihdr, 4, h);
        ihdr[8] = 8; ihdr[9] = 2; // 8 bits per channel, colour type RGB
        WriteChunk(png, "IHDR", ihdr);
        WriteChunk(png, "IDAT", compressed.ToArray());
        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    static void WriteBigEndian(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)(value >> 24); buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8); buffer[offset + 3] = (byte)value;
    }

    static void WriteChunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; WriteBigEndian(len, 0, data.Length); s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes); s.Write(data);
        uint crc = Crc32(typeBytes, 0xFFFFFFFF); crc = Crc32(data, crc) ^ 0xFFFFFFFF;
        var crcBytes = new byte[4]; WriteBigEndian(crcBytes, 0, unchecked((int)crc)); s.Write(crcBytes);
    }

    static readonly uint[] CrcTable = BuildCrcTable();

    static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    static uint Crc32(byte[] data, uint crc)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
