using System.Globalization;
using System.Text.Json;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>Loads committed oracle goldens (tests/Tetra3Sharp.Tests/Oracle, copied to the output folder).</summary>
internal static class OracleData
{
    public static JsonDocument Load(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Oracle", fileName);
        return JsonDocument.Parse(File.ReadAllBytes(path));
    }

    /// <summary>Big-endian hex float bits (<c>struct.pack('>f')</c>) as raw bits.</summary>
    public static uint F32Bits(string hex) => uint.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    /// <summary>Big-endian hex float bits as a float.</summary>
    public static float F32(string hex) => BitConverter.UInt32BitsToSingle(F32Bits(hex));

    /// <summary>Big-endian hex double bits (<c>struct.pack('>d')</c>) as a double.</summary>
    public static double F64(string hex) =>
        BitConverter.UInt64BitsToDouble(ulong.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture));
}
