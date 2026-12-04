using Microsoft.Extensions.Logging;
using System.Text;
using Tetra3Sharp.Catalogs;

namespace Tetra3Sharp;

/// <summary>
/// Reader for the fixed-width Hipparcos catalog (new reduction, I/311, <c>hip2.dat</c>). The catalog can be downloaded from
/// <c>http://cdsarc.u-strasbg.fr/ftp/I/311/hip2.dat.gz</c> (decompress it first).
/// </summary>
/// <remarks>
/// The public entry point takes a path; lines that do not parse are counted and logged as a
/// warning.
/// </remarks>
public static class HipparcosCatalog
{
    /// <summary>Highest column offset the parser reads is the B−V field ending at 158.</summary>
    private const int MinRecordBytes = 158;

    /// <summary>
    /// Reads every record of a Hipparcos catalog file. Lines that
    /// are too short or whose fields do not parse are skipped.
    /// </summary>
    /// <exception cref="Tetra3Exception">
    /// <see cref="Tetra3ErrorKind.Io"/> if the file cannot be read or is not valid UTF-8;
    /// <see cref="Tetra3ErrorKind.InvalidCatalog"/> if it has non-empty lines but none parses (a
    /// wrong-format file).
    /// </exception>
    public static HipparcosStar[] LoadHipparcosCatalog(string path) => LoadHipparcosCatalog(path, out _);

    /// <summary><see cref="LoadHipparcosCatalog(string)"/>, also giving the number of non-empty lines skipped.</summary>
    internal static HipparcosStar[] LoadHipparcosCatalog(string path, out int skippedLines)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (Exception e) when (Tetra3Exception.IsFileError(e))
        {
            throw Tetra3Exception.FromFileError(e);
        }

        // The whole file must be UTF-8 (a BOM is kept as U+FEFF, so the first line does not parse).
        if (!System.Text.Unicode.Utf8.IsValid(data))
        {
            throw Tetra3Exception.Io(new IOException("stream did not contain valid UTF-8"));
        }

        int totalLines = 0;
        foreach (Range line in Lines(data))
        {
            if (!IsBlank(data.AsSpan(line))) totalLines++;
        }
        HipparcosStar[] stars = ParseRecords(data);

        // A wrong-format file parses to zero stars but would otherwise build a useless (empty)
        // database without any error; surface that here.
        if (totalLines > 0 && stars.Length == 0)
        {
            throw Tetra3Exception.InvalidCatalog(
                $"Hipparcos catalog: parsed 0 stars from {totalLines} non-empty lines (wrong format?)");
        }
        skippedLines = totalLines - stars.Length;
        if (skippedLines > 0 && Log.For(LogLevel.Warning) is { } log) Log.HipparcosSkipped(log, skippedLines);
        return stars;
    }

    /// <summary>Every line of UTF-8 <paramref name="data"/> that parses, in order.</summary>
    internal static HipparcosStar[] ParseRecords(ReadOnlySpan<byte> data)
    {
        var stars = new List<HipparcosStar>();
        foreach (Range line in Lines(data))
        {
            if (TryParseRecord(data[line], out HipparcosStar star)) stars.Add(star);
        }
        return [.. stars];
    }

    /// <summary>
    /// Parses one fixed-width record. Columns are byte ranges; each must be
    /// valid UTF-8 on its own (a multi-byte character straddling a column boundary makes the line
    /// malformed), and is trimmed before parsing.
    /// </summary>
    internal static bool TryParseRecord(ReadOnlySpan<byte> record, out HipparcosStar star)
    {
        star = default;
        if (record.Length < MinRecordBytes) return false;

        if (!CatalogNumberParser.TryParseUInt32(Column(record, 0, 6) ?? "", out uint hip)
            || !CatalogNumberParser.TryParseDouble(Column(record, 15, 28) ?? "", out double ra)
            || !CatalogNumberParser.TryParseDouble(Column(record, 29, 42) ?? "", out double dec)
            || !CatalogNumberParser.TryParseDouble(Column(record, 51, 59) ?? "", out double pmRa)
            || !CatalogNumberParser.TryParseDouble(Column(record, 60, 68) ?? "", out double pmDec)
            || !CatalogNumberParser.TryParseSingle(Column(record, 129, 136) ?? "", out float hpmag)
            || !CatalogNumberParser.TryParseSingle(Column(record, 152, 158) ?? "", out float bV))
        {
            return false;
        }
        star = new HipparcosStar(hip, ra, dec, pmRa, pmDec, hpmag, bV);
        return true;
    }

    /// <summary>
    /// Bytes <c>start..end</c> as trimmed text, or <c>null</c> if they are not valid UTF-8. Callers
    /// pass <c>null</c> on as an empty string, which fails every parser, so the record is skipped.
    /// </summary>
    private static string? Column(ReadOnlySpan<byte> record, int start, int end) =>
        CatalogNumberParser.TrimmedUtf8(record[start..end]);

    /// <summary>
    /// The lines of <paramref name="data"/>: split at <c>\n</c>, dropping one <c>\r</c> before it; the final line needs no
    /// terminator and an empty final piece is not a line. A bare <c>\r</c> is not a line break.
    /// </summary>
    private static List<Range> Lines(ReadOnlySpan<byte> data)
    {
        var lines = new List<Range>();
        int start = 0;
        while (start < data.Length)
        {
            int nl = data[start..].IndexOf((byte)'\n');
            if (nl < 0)
            {
                lines.Add(start..data.Length);
                break;
            }
            int end = start + nl;
            int contentEnd = end > start && data[end - 1] == (byte)'\r' ? end - 1 : end;
            lines.Add(start..contentEnd);
            start = end + 1;
        }
        return lines;
    }

    /// <summary>Whether a valid UTF-8 line is empty once trimmed of white space.</summary>
    private static bool IsBlank(ReadOnlySpan<byte> line)
    {
        // Fast path: an ASCII non-whitespace byte decides it.
        foreach (byte b in line)
        {
            if (b < 0x80 && !CatalogNumberParser.IsWhiteSpace((char)b)) return false;
        }
        return CatalogNumberParser.Trim(Encoding.UTF8.GetString(line)).IsEmpty;
    }
}
