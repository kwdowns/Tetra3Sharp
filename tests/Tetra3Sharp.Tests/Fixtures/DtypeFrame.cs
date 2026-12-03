using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The synthetic frames of <c>tools/oracle/extract_dtypes.py</c>, rebuilt from their parameters with
/// the same integer arithmetic: an xorshift32 noise field plus integer star profiles, then one array
/// per input type. Every array is compared with the golden's sha256 before it is used.
/// </summary>
internal sealed class DtypeFrame
{
    public const int VMax = 50000;

    public DtypeFrame(int width, int height, uint seed, int stars)
    {
        Width = width;
        Height = height;
        V = Field(width, height, seed, stars);
        int n = width * height;
        U8 = new byte[n];
        U16 = new ushort[n];
        I16 = new short[n];
        F32 = new float[n];
        F64 = new double[n];
        Rgb8 = new byte[n * 3];
        Rgba8 = new byte[n * 4];
        Rgb16 = new ushort[n * 3];
        Rgba16 = new ushort[n * 4];
        Rgb32F = new float[n * 3];
        Rgba32F = new float[n * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                long v = V[i];
                long v8 = v * 255 / VMax;
                U8[i] = (byte)v8;
                U16[i] = (ushort)v;
                I16[i] = (short)(v - 20000);
                F32[i] = (float)v / 3f;
                F64[i] = ((double)v / 3.0) + ((double)(x % 7) * Math.Pow(2.0, -40));

                byte r8 = (byte)Math.Clamp(v8 + (x % 5), 0, 255);
                byte g8 = (byte)v8;
                byte b8 = (byte)Math.Clamp(v8 - (y % 3), 0, 255);
                byte a8 = (byte)(((x * 7) + y) & 255);
                Set<byte>(Rgb8, i, 3, r8, g8, b8, 0);
                Set<byte>(Rgba8, i, 4, r8, g8, b8, a8);

                ushort r16 = (ushort)v;
                ushort g16 = (ushort)Math.Min(v + (x % 11), 65535);
                ushort b16 = (ushort)(v ^ (y & 15));
                ushort a16 = (ushort)(((x * 131) + (y * 7)) & 0xFFFF);
                Set<ushort>(Rgb16, i, 3, r16, g16, b16, 0);
                Set<ushort>(Rgba16, i, 4, r16, g16, b16, a16);

                float vf = v;
                float rf = vf / 3f, gf = vf / 5f, bf = vf / 7f, af = x % 13;
                Set(Rgb32F, i, 3, rf, gf, bf, 0f);
                Set(Rgba32F, i, 4, rf, gf, bf, af);
            }
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>The integer field, row-major (int64 as in the script).</summary>
    public long[] V { get; }

    public byte[] U8 { get; }

    public ushort[] U16 { get; }

    public short[] I16 { get; }

    public float[] F32 { get; }

    public double[] F64 { get; }

    public byte[] Rgb8 { get; }

    public byte[] Rgba8 { get; }

    public ushort[] Rgb16 { get; }

    public ushort[] Rgba16 { get; }

    public float[] Rgb32F { get; }

    public float[] Rgba32F { get; }

    /// <summary>sha256 of the array's little-endian bytes, lowercase hex (as numpy <c>tobytes()</c>).</summary>
    public static string Sha256<T>(T[] a)
        where T : unmanaged
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("little-endian only");
        return Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(a.AsSpan()))).ToLowerInvariant();
    }

    private static void Set<T>(T[] a, int i, int ch, T r, T g, T b, T alpha)
    {
        a[i * ch] = r;
        a[(i * ch) + 1] = g;
        a[(i * ch) + 2] = b;
        if (ch == 4) a[(i * ch) + 3] = alpha;
    }

    private static long[] Field(int w, int h, uint seed, int stars)
    {
        uint s = seed == 0 ? 1u : seed;
        uint Next()
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return s;
        }

        var v = new long[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) v[(y * w) + x] = 2000 + (x * 600L / w) + (Next() % 400);
        }
        for (int k = 0; k < stars; k++)
        {
            long cx4 = 24 + (Next() % (uint)((4 * w) - 48));
            long cy4 = 24 + (Next() % (uint)((4 * h) - 48));
            long amp = 3000 + (Next() % 40000);
            for (int y = 0; y < h; y++)
            {
                long dy = (4 * y) - cy4;
                if (Math.Abs(dy) > 64) continue;
                for (int x = 0; x < w; x++)
                {
                    long dx = (4 * x) - cx4;
                    if (Math.Abs(dx) > 64) continue;
                    long d2 = (dx * dx) + (dy * dy);
                    v[(y * w) + x] += amp * 4096 / (4096 + (d2 * d2));
                }
            }
        }
        long hx = Next() % (uint)w;
        long hy = Next() % (uint)h;
        v[(hy * w) + hx] += 30000;
        for (int i = 0; i < v.Length; i++) v[i] = Math.Min(v[i], VMax);
        return v;
    }
}
