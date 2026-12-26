using System.Collections.Concurrent;
using System.Text;

namespace ReportEngine;

public sealed record FontFace(string Family, int Weight, string Style, string File, string UnicodeRange);

/// <summary>One face of a font a tenant uploaded: a family in one weight, upright or italic.</summary>
public sealed record FontFile(string Family, int Weight, bool Italic, string Format, byte[] Content)
{
    /// <summary>How CSS names the format, and the type it is served as.</summary>
    public static (string Css, string ContentType)? Describe(string format) => format switch
    {
        "woff2" => ("woff2", "font/woff2"),
        "woff" => ("woff", "font/woff"),
        "ttf" => ("truetype", "font/ttf"),
        "otf" => ("opentype", "font/otf"),
        _ => null
    };

    /// <summary>The format of a font file, judged by its first bytes and never by its name. Null when it is not a font this service takes.</summary>
    public static string? FormatOf(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12) return null;
        if (bytes[..4].SequenceEqual("wOF2"u8)) return "woff2";
        if (bytes[..4].SequenceEqual("wOFF"u8)) return "woff";
        if (bytes[..4].SequenceEqual("OTTO"u8)) return "otf";
        if (bytes[..4].SequenceEqual(new byte[] { 0, 1, 0, 0 }) || bytes[..4].SequenceEqual("true"u8)) return "ttf";
        return null;
    }
}

/// <summary>
/// The fonts the engine can use: the ones built in, and the ones a tenant has uploaded. The designer loads the
/// same files, so text is measured with the same font on the canvas and in the PDF.
/// </summary>
public static class FontRegistry
{
    const string Latin = "U+0000-00FF,U+0131,U+0152-0153,U+02BB-02BC,U+02C6,U+02DA,U+02DC,U+0304,U+0308,U+0329,U+2000-206F,U+20AC,U+2122,U+2191,U+2193,U+2212,U+2215,U+FEFF,U+FFFD";
    const string LatinExt = "U+0100-02BA,U+02BD-02C5,U+02C7-02CC,U+02CE-02D7,U+02DD-02FF,U+0304,U+0308,U+0329,U+1D00-1DBF,U+1E00-1E9F,U+1EF2-1EFF,U+2020,U+20A0-20AB,U+20AD-20C0,U+2113,U+2C60-2C7F,U+A720-A7FF";
    const string Bengali = "U+0951-0952,U+0964-0965,U+0980-09FE,U+1CD0,U+1CD2,U+1CD5-1CD6,U+1CD8,U+1CE1,U+1CEA,U+1CED,U+1CF2,U+1CF5-1CF7,U+200C-200D,U+20B9,U+25CC,U+A8F1";

    public const string DefaultFamily = "Noto Sans";

    public static readonly IReadOnlyList<FontFace> Faces =
    [
        new("Noto Sans", 400, "normal", "noto-sans-latin-ext-400-normal.woff2", LatinExt),
        new("Noto Sans", 400, "normal", "noto-sans-latin-400-normal.woff2", Latin),
        new("Noto Sans", 700, "normal", "noto-sans-latin-ext-700-normal.woff2", LatinExt),
        new("Noto Sans", 700, "normal", "noto-sans-latin-700-normal.woff2", Latin),
        // Bengali script, with the Latin letters and digits that go with it, so one family sets a whole Bengali report.
        new("Noto Sans Bengali", 400, "normal", "noto-sans-bengali-bengali-400-normal.woff2", Bengali),
        new("Noto Sans Bengali", 400, "normal", "noto-sans-bengali-latin-400-normal.woff2", Latin),
        new("Noto Sans Bengali", 700, "normal", "noto-sans-bengali-bengali-700-normal.woff2", Bengali),
        new("Noto Sans Bengali", 700, "normal", "noto-sans-bengali-latin-700-normal.woff2", Latin),
    ];

    public static IReadOnlyList<string> Families => Faces.Select(f => f.Family).Distinct().ToList();

    /// <summary>True for a family that is built in. A tenant cannot upload a font under such a name.</summary>
    public static bool IsBuiltIn(string family) => Faces.Any(f => string.Equals(f.Family, family, StringComparison.OrdinalIgnoreCase));

    static readonly ConcurrentDictionary<string, byte[]?> Files = new();
    static readonly ConcurrentDictionary<string, string> InlineByFamily = new(StringComparer.Ordinal);

    /// <summary>The bytes of a registered font file, or null when the name is not in the registry.</summary>
    public static byte[]? Read(string file) => Files.GetOrAdd(file, name =>
    {
        if (!Faces.Any(f => f.File == name)) return null;   // only registered names are ever opened
        using var stream = typeof(FontRegistry).Assembly.GetManifestResourceStream("fonts/" + name);
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    });

    /// <summary>@font-face rules with every built-in font embedded.</summary>
    public static string InlineCss() => InlineCss(Families);

    /// <summary>
    /// @font-face rules with the fonts embedded, so the HTML handed to Chromium needs no other file.
    /// Only the families a document uses are embedded: a report in one font does not carry the others.
    /// </summary>
    public static string InlineCss(IEnumerable<string> families, IReadOnlyList<FontFile>? uploaded = null)
    {
        var css = new StringBuilder();
        var wanted = families.ToHashSet(StringComparer.Ordinal);
        foreach (string family in Families.Where(wanted.Contains))
            css.Append(InlineByFamily.GetOrAdd(family, name => Css(Faces.Where(f => f.Family == name), face => "data:font/woff2;base64," + Convert.ToBase64String(Read(face.File)!))));
        foreach (var font in (uploaded ?? []).Where(f => wanted.Contains(f.Family)))
            css.Append(UploadedRule(font, $"data:{FontFile.Describe(font.Format)!.Value.ContentType};base64,{Convert.ToBase64String(font.Content)}"));
        return css.ToString();
    }

    /// <summary>@font-face rules that load the built-in fonts from <paramref name="baseUrl"/>, for the designer.</summary>
    public static string LinkedCss(string baseUrl) => Css(Faces, face => baseUrl.TrimEnd('/') + "/" + face.File);

    /// <summary>The @font-face rule of an uploaded font, loading it from <paramref name="source"/>.</summary>
    public static string UploadedRule(FontFile font, string source) =>
        $"@font-face{{font-family:'{font.Family}';font-style:{(font.Italic ? "italic" : "normal")};font-weight:{font.Weight};font-display:block;" +
        $"src:url({source}) format('{FontFile.Describe(font.Format)!.Value.Css}')}}\n";

    static string Css(IEnumerable<FontFace> faces, Func<FontFace, string> source)
    {
        var css = new StringBuilder();
        foreach (var face in faces)
            css.Append($"@font-face{{font-family:'{face.Family}';font-style:{face.Style};font-weight:{face.Weight};font-display:block;")
               .Append($"src:url({source(face)}) format('woff2');unicode-range:{face.UnicodeRange}}}\n");
        return css.ToString();
    }
}
