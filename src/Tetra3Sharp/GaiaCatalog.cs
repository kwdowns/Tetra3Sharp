// Ported to C# from tetra3 0.14.0 (src/catalogs/gaia.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers;
using System.Buffers.Binary;
using Microsoft.Extensions.Logging;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>The <c>GDR3</c> binary Gaia catalog reader (<c>catalogs/gaia.rs</c>).</summary>
public static class GaiaCatalog
{
    private const int HeaderSize = 16;
    private const int RecordSize = 36;

    // Records per streamed chunk (64 KiB-ish); the whole star block is never held at once.
    private const int ChunkRecords = 1820;

    /// <summary><c>load_gaia_binary</c>.</summary>
    public static GaiaStar[] LoadGaiaBinary(string path) => LoadGaiaBinary(path, out _);

    /// <summary>
    /// <c>load_gaia_binary</c>: loads a Gaia catalog from the binary format.
    /// <list type="bullet">
    /// <item>Header: magic <c>"GDR3"</c> (4 bytes) + version (u32 LE, value 1) + num_stars (u64 LE).</item>
    /// <item>Per star (36 bytes): source_id (i64 LE) + ra (f64 LE) + dec (f64 LE) + mag (f32 LE) +
    /// pmra (f32 LE) + pmdec (f32 LE).</item>
    /// </list>
    /// The file must hold at least the claimed star block; trailing bytes are ignored. Records with a
    /// non-finite ra, dec, mag, pmra or pmdec are skipped and counted.
    /// </summary>
    /// <exception cref="Tetra3Exception"><see cref="Tetra3ErrorKind.Io"/> or <see cref="Tetra3ErrorKind.InvalidCatalog"/>.</exception>
    internal static GaiaStar[] LoadGaiaBinary(string path, out GaiaLoadInfo info)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.SequentialScan);
            return Load(file, out info);
        }
        catch (IOException e)
        {
            throw Tetra3Exception.Io(e);
        }
        catch (UnauthorizedAccessException e)
        {
            throw Tetra3Exception.Io(new IOException(e.Message, e));
        }
    }

    private static GaiaStar[] Load(FileStream file, out GaiaLoadInfo info)
    {
        Span<byte> header = stackalloc byte[HeaderSize];
        file.ReadExactly(header);

        // Validate magic
        if (!header[..4].SequenceEqual("GDR3"u8))
        {
            throw Tetra3Exception.InvalidCatalog("Gaia binary: expected magic 'GDR3'");
        }

        // Validate version
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]);
        if (version != 1)
        {
            throw Tetra3Exception.InvalidCatalog($"Gaia binary: unsupported version {version}, expected 1");
        }

        ulong numStars = BinaryPrimitives.ReadUInt64LittleEndian(header[8..16]);

        // A corrupt or truncated header could claim a huge num_stars; require at least the claimed
        // star block before allocating anything. Trailing bytes are tolerated and ignored.
        ulong expectedBytes;
        try
        {
            expectedBytes = checked(numStars * RecordSize);
        }
        catch (OverflowException)
        {
            throw Tetra3Exception.InvalidCatalog("Gaia binary: num_stars * record_size overflows");
        }
        long len = file.Length;
        ulong dataBytes = len > HeaderSize ? (ulong)(len - HeaderSize) : 0UL;
        if (dataBytes < expectedBytes)
        {
            throw Tetra3Exception.InvalidCatalog(
                $"Gaia binary: header claims {numStars} stars ({expectedBytes} bytes) but file has only {dataBytes} data bytes");
        }
        if (dataBytes > expectedBytes && Log.For(LogLevel.Debug) is { } log) Log.GaiaTrailingBytes(log, dataBytes - expectedBytes, numStars);
        if (numStars > (ulong)Array.MaxLength)
        {
            // Rust converts the count to usize first; on a 64-bit target that cannot fail, but a
            // .NET array cannot hold more than Array.MaxLength elements.
            throw Tetra3Exception.InvalidCatalog("Gaia binary: num_stars exceeds addressable memory");
        }

        int n = (int)numStars;
        var stars = new GaiaStar[n];
        int kept = 0;
        long nonFinite = 0;
        byte[] chunk = ArrayPool<byte>.Shared.Rent(ChunkRecords * RecordSize);
        try
        {
            for (int done = 0; done < n;)
            {
                int count = Math.Min(ChunkRecords, n - done);
                Span<byte> buf = chunk.AsSpan(0, count * RecordSize);
                file.ReadExactly(buf);
                for (int i = 0; i < count; i++)
                {
                    ReadOnlySpan<byte> rec = buf.Slice(i * RecordSize, RecordSize);
                    long sourceId = BinaryPrimitives.ReadInt64LittleEndian(rec[0..8]);
                    double ra = BinaryPrimitives.ReadDoubleLittleEndian(rec[8..16]);
                    double dec = BinaryPrimitives.ReadDoubleLittleEndian(rec[16..24]);
                    float mag = BinaryPrimitives.ReadSingleLittleEndian(rec[24..28]);
                    float pmra = BinaryPrimitives.ReadSingleLittleEndian(rec[28..32]);
                    float pmdec = BinaryPrimitives.ReadSingleLittleEndian(rec[32..36]);

                    // A NaN/inf position or magnitude would land the star in a bogus spatial-index
                    // bin (or drop it from every magnitude cut), and a non-finite proper motion
                    // poisons epoch propagation. Skip such records and report the count instead.
                    if (!(double.IsFinite(ra) && double.IsFinite(dec) && float.IsFinite(mag)
                          && float.IsFinite(pmra) && float.IsFinite(pmdec)))
                    {
                        nonFinite++;
                        continue;
                    }

                    stars[kept++] = new GaiaStar(sourceId, (float)ra, (float)dec, mag, pmra, pmdec);
                }
                done += count;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        if (kept != n)
        {
            Array.Resize(ref stars, kept);
        }
        if (nonFinite > 0 && Log.For(LogLevel.Warning) is { } warnLog) Log.GaiaNonFinite(warnLog, nonFinite);
        info = new GaiaLoadInfo(numStars, nonFinite, dataBytes - expectedBytes);
        return stars;
    }
}
