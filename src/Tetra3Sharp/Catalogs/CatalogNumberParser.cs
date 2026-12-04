using System.Globalization;
using System.Text;

namespace Tetra3Sharp.Catalogs;

/// <summary>
/// Strict trimming and number parsing for the fixed-width text catalog. A field is trimmed of
/// Unicode white space, then must match a strict grammar: .NET's parsers accept more
/// (surrounding whitespace, culture symbols, <c>"Infinity"</c>, hex), so the grammar is checked
/// here first and .NET only converts the digits (rounded correctly to the nearest value).
/// </summary>
internal static class CatalogNumberParser
{
    /// <summary>
    /// Whether <paramref name="c"/> has the Unicode <c>White_Space</c> property. Spelled out rather than
    /// <see cref="char.IsWhiteSpace(char)"/> so the set cannot drift with the runtime's tables.
    /// </summary>
    public static bool IsWhiteSpace(char c) => (int)c switch
    {
        >= 0x09 and <= 0x0D => true,
        0x20 or 0x85 or 0xA0 or 0x1680 => true,
        >= 0x2000 and <= 0x200A => true,
        0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000 => true,
        _ => false,
    };

    /// <summary><paramref name="s"/> without leading and trailing <see cref="IsWhiteSpace"/> characters.</summary>
    public static ReadOnlySpan<char> Trim(ReadOnlySpan<char> s)
    {
        int start = 0;
        while (start < s.Length && IsWhiteSpace(s[start])) start++;
        int end = s.Length;
        while (end > start && IsWhiteSpace(s[end - 1])) end--;
        return s[start..end];
    }

    /// <summary>
    /// The text of a column of a UTF-8 record, trimmed, or <c>null</c> if the bytes are not valid
    /// UTF-8.
    /// </summary>
    public static string? TrimmedUtf8(ReadOnlySpan<byte> bytes)
    {
        if (!System.Text.Unicode.Utf8.IsValid(bytes)) return null;
        return Trim(Encoding.UTF8.GetString(bytes)).ToString();
    }

    /// <summary>Parse a <see cref="uint"/>: an optional <c>+</c>, then one or more ASCII digits, no overflow.</summary>
    public static bool TryParseUInt32(string s, out uint value)
    {
        value = 0;
        ReadOnlySpan<char> d = s;
        if (d.Length > 0 && d[0] == '+') d = d[1..];
        if (d.IsEmpty) return false;
        uint v = 0;
        foreach (char c in d)
        {
            if (c is < '0' or > '9') return false;
            uint digit = (uint)(c - '0');
            if (v > (uint.MaxValue - digit) / 10) return false;
            v = (v * 10) + digit;
        }
        value = v;
        return true;
    }

    /// <summary>Parse a <see cref="double"/> written in the grammar of <see cref="Classify"/>.</summary>
    public static bool TryParseDouble(string s, out double value)
    {
        value = 0;
        switch (Classify(s, out bool negative))
        {
            case FloatForm.Invalid:
                return false;
            case FloatForm.Infinity:
                value = negative ? double.NegativeInfinity : double.PositiveInfinity;
                return true;
            case FloatForm.NaN:
                // "nan" gives the positive quiet NaN (sign bit clear) and "-nan" its negation;
                // .NET's NaN constant has the sign bit set, so the bits are spelled out.
                value = BitConverter.Int64BitsToDouble(negative ? unchecked((long)0xFFF8_0000_0000_0000UL) : 0x7FF8_0000_0000_0000L);
                return true;
            default:
                value = double.Parse(s, Styles, CultureInfo.InvariantCulture);
                return true;
        }
    }

    /// <summary>Parse a <see cref="float"/> like <see cref="TryParseDouble"/> (rounded straight to float, not through double).</summary>
    public static bool TryParseSingle(string s, out float value)
    {
        value = 0;
        switch (Classify(s, out bool negative))
        {
            case FloatForm.Invalid:
                return false;
            case FloatForm.Infinity:
                value = negative ? float.NegativeInfinity : float.PositiveInfinity;
                return true;
            case FloatForm.NaN:
                value = BitConverter.Int32BitsToSingle(negative ? unchecked((int)0xFFC0_0000U) : 0x7FC0_0000);
                return true;
            default:
                value = float.Parse(s, Styles, CultureInfo.InvariantCulture);
                return true;
        }
    }

    private const NumberStyles Styles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    private enum FloatForm
    {
        Invalid,
        Number,
        Infinity,
        NaN,
    }

    /// <summary>
    /// The accepted float grammar: an optional sign, then <c>inf</c>,
    /// <c>infinity</c> or <c>nan</c> (any case), or a decimal: digits with an optional <c>.</c> (at least
    /// one digit on either side), then an optional exponent <c>e</c>/<c>E</c>, optional sign, digits.
    /// </summary>
    private static FloatForm Classify(ReadOnlySpan<char> s, out bool negative)
    {
        negative = false;
        if (s.Length > 0 && (s[0] == '+' || s[0] == '-'))
        {
            negative = s[0] == '-';
            s = s[1..];
        }
        if (s.Equals("inf", StringComparison.OrdinalIgnoreCase) || s.Equals("infinity", StringComparison.OrdinalIgnoreCase))
        {
            return FloatForm.Infinity;
        }
        if (s.Equals("nan", StringComparison.OrdinalIgnoreCase)) return FloatForm.NaN;

        int i = 0;
        int intDigits = CountDigits(s, ref i);
        int fracDigits = 0;
        if (i < s.Length && s[i] == '.')
        {
            i++;
            fracDigits = CountDigits(s, ref i);
        }
        if (intDigits + fracDigits == 0) return FloatForm.Invalid;
        if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
        {
            i++;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
            if (CountDigits(s, ref i) == 0) return FloatForm.Invalid;
        }
        return i == s.Length ? FloatForm.Number : FloatForm.Invalid;
    }

    private static int CountDigits(ReadOnlySpan<char> s, ref int i)
    {
        int start = i;
        while (i < s.Length && s[i] is >= '0' and <= '9') i++;
        return i - start;
    }
}
