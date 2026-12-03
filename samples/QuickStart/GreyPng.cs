using System.Buffers.Binary;
using System.IO.Compression;

namespace QuickStart;

/// <summary>A minimal decoder for 8-bit greyscale, non-interlaced PNG files (enough for this sample).</summary>
internal static class GreyPng
{
    public static (byte[] Pixels, int Width, int Height) Decode(byte[] file)
    {
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (file.Length < 8 || !file.AsSpan(0, 8).SequenceEqual(signature)) throw new InvalidDataException("not a PNG file");
        int pos = 8, width = 0, height = 0;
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
                if (data[8] != 8 || data[9] != 0 || data[12] != 0)
                {
                    throw new InvalidDataException("only 8-bit greyscale, non-interlaced PNG files are supported");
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
        byte[] zero = new byte[width];
        for (int r = 0; r < height; r++)
        {
            int filter = raw[r * (width + 1)];
            ReadOnlySpan<byte> src = raw.AsSpan((r * (width + 1)) + 1, width);
            Span<byte> cur = px.AsSpan(r * width, width);
            ReadOnlySpan<byte> prev = r > 0 ? px.AsSpan((r - 1) * width, width) : zero;
            for (int c = 0; c < width; c++)
            {
                int a = c > 0 ? cur[c - 1] : 0, b = prev[c], d = c > 0 ? prev[c - 1] : 0;
                int pred = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) >> 1,
                    4 => Paeth(a, b, d),
                    _ => throw new InvalidDataException($"PNG filter {filter}"),
                };
                cur[c] = (byte)(src[c] + pred);
            }
        }
        return (px, width, height);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
