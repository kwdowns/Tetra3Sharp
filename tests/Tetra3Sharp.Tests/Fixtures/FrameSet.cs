using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The rendered truth frames under <c>$TETRA3_FRAMES_DIR/&lt;set&gt;/</c> (not in the repository, produced by
/// <c>tools/starfield/render.py</c>), found by walking up from the test output folder. Each PNG is
/// checked against the manifest's file and pixel sha256 before use.
/// </summary>
internal static class FrameSet
{
    /// <summary>The environment variable naming the folder of frame sets (<c>&lt;set&gt;/manifest.json</c>).</summary>
    public const string Variable = "TETRA3_FRAMES_DIR";

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>The directory of frame set <paramref name="set"/>, or null when it is not present.</summary>
    public static string? Find(string set)
    {
        if (Environment.GetEnvironmentVariable(Variable) is not { Length: > 0 } root) return null;
        string dir = Path.Combine(root, set);
        return File.Exists(Path.Combine(dir, "manifest.json")) ? dir : null;
    }

    /// <summary>The directory of frame set <paramref name="set"/>; skips the calling test when it is absent.</summary>
    public static string Require(string set)
    {
        string? dir = Find(set);
        if (dir is null) Assert.Skip($"frame set {set} (manifest.json) not found: set {Variable} to the folder holding the rendered frame sets");
        return dir!;
    }

    /// <summary>Loads frame <paramref name="name"/> of the set in <paramref name="dir"/>, verifying both sha256s.</summary>
    public static LumaFrame Load(string dir, string name, string expectedPngSha256)
    {
        using JsonDocument man = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "manifest.json")));
        JsonElement entry = default;
        bool found = false;
        foreach (JsonElement e in man.RootElement.GetProperty("frames").EnumerateArray())
        {
            if (e.GetProperty("name").GetString() == name)
            {
                entry = e;
                found = true;
                break;
            }
        }
        Assert.True(found, $"{name} not in {dir}/manifest.json");
        string png = Path.Combine(dir, entry.GetProperty("png").GetString()!);
        byte[] file = File.ReadAllBytes(png);
        string sha = Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant();
        Assert.True(sha == expectedPngSha256, $"{png}: sha256 {sha}, the golden expects {expectedPngSha256}");
        LumaFrame frame = DecodeGrey8(name, file);
        string pixelSha = Convert.ToHexString(SHA256.HashData(frame.Pixels)).ToLowerInvariant();
        Assert.True(
            pixelSha == entry.GetProperty("pixel_sha256").GetString(),
            $"{png}: decoded pixel sha256 {pixelSha} differs from the manifest");
        return frame;
    }

    /// <summary>
    /// Minimal PNG decoder for what the renderer writes: 8-bit greyscale (colour type 0), not
    /// interlaced, any of the five row filters.
    /// </summary>
    public static LumaFrame DecodeGrey8(string name, byte[] file)
    {
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(PngSignature)) throw new InvalidDataException("not a PNG");
        int pos = 8;
        int width = 0, height = 0;
        using var idat = new MemoryStream();
        while (pos + 8 <= file.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(file, pos + 4, 4);
            ReadOnlySpan<byte> data = file.AsSpan(pos + 8, len);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                byte bitDepth = data[8], colorType = data[9], interlace = data[12];
                if (bitDepth != 8 || colorType != 0 || interlace != 0)
                {
                    throw new InvalidDataException($"unsupported PNG: depth {bitDepth}, colour type {colorType}, interlace {interlace}");
                }
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }
            pos += 12 + len;
        }

        idat.Position = 0;
        byte[] raw = new byte[(long)(width + 1) * height];
        using (var z = new ZLibStream(idat, CompressionMode.Decompress))
        {
            z.ReadExactly(raw);
        }

        byte[] px = new byte[width * height];
        for (int r = 0; r < height; r++)
        {
            int filter = raw[r * (width + 1)];
            ReadOnlySpan<byte> src = raw.AsSpan((r * (width + 1)) + 1, width);
            Span<byte> cur = px.AsSpan(r * width, width);
            ReadOnlySpan<byte> prev = r > 0 ? px.AsSpan((r - 1) * width, width) : new byte[width];
            for (int c = 0; c < width; c++)
            {
                int a = c > 0 ? cur[c - 1] : 0;
                int b = prev[c];
                int cc = c > 0 ? prev[c - 1] : 0;
                int pred = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) >> 1,
                    4 => Paeth(a, b, cc),
                    _ => throw new InvalidDataException($"PNG filter {filter}"),
                };
                cur[c] = (byte)(src[c] + pred);
            }
        }
        return new LumaFrame(name, width, height, px);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }
}
