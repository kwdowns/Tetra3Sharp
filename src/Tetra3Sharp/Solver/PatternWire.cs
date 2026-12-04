using System.Buffers.Binary;
using System.Numerics;
using Tetra3Sharp.Format;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Wire format of the pattern hash table (<see cref="PatternCatalog"/>), database format version 2.
/// </summary>
/// <remarks>
/// <para>
/// Serialized as three fields: the slot count (<see cref="ulong"/>), the bitmap (bytes) and the
/// packed entries (bytes). The bitmap holds <c>ceil(slots / 64)</c> little-endian <see cref="ulong"/>
/// words with bit <c>i</c> set iff slot <c>i</c> is occupied; the packed bytes hold the occupied
/// entries in slot order, <see cref="PatternCatalog.PackedEntryBytes"/> each (four <see cref="uint"/>
/// star indices, a <see cref="float"/> largest edge, a <see cref="ushort"/> key hash; all
/// little-endian).
/// </para>
/// <para>
/// This is the in-memory layout of <see cref="PatternCatalog"/> minus its rank directory, so loading
/// is a bounds check, a copy of the packed section, and a popcount pass over the bitmap — nothing is
/// expanded per slot.
/// </para>
/// <para>
/// <see cref="Write"/> and <see cref="Read"/> encode and decode it with the postcard codec. Slot
/// counts are <c>int</c>, so a table of more than <see cref="int.MaxValue"/> slots fails the
/// first check ("do not fit in memory").
/// </para>
/// </remarks>
internal static class PatternWire
{
    /// <summary>
    /// Largest table accepted relative to its occupied entries, plus slack for tiny tables.
    /// Generation always produces load factor ≈ 0.5 (2 slots per entry). The bitmap-length check
    /// already ties the slot count to the file size (8 slots per bitmap byte); this tightens the
    /// slots-per-file-byte ratio for a file written by other software.
    /// </summary>
    private const ulong MaxSlotsPerEntry = 16;
    private const ulong SlotSlack = 1024;

    /// <summary>
    /// Rebuild the table from its wire sections, checking every relation the rank directory relies on
    /// so a corrupt or hostile file fails here instead of indexing out of bounds at probe time.
    /// <paramref name="store"/> supplies the packed section's storage once the checks pass (a copy,
    /// or a range of the buffer <paramref name="packed"/> borrows from).
    /// </summary>
    /// <returns><c>null</c> and the reason in <paramref name="error"/> on failure.</returns>
    public static PatternCatalog? Unpack(
        ulong nSlots,
        ReadOnlySpan<byte> bitmap,
        ReadOnlySpan<byte> packed,
        Func<PackedStore> store,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (nSlots > int.MaxValue)
        {
            error = $"pattern table: {nSlots} slots do not fit in memory";
            return null;
        }
        int n = (int)nSlots;
        int nWords = (int)(((long)n + 63) / 64);
        if ((long)bitmap.Length != (long)nWords * 8)
        {
            error = $"pattern table: occupancy bitmap is {bitmap.Length} bytes, expected {(long)nWords * 8} for {n} slots";
            return null;
        }
        if (packed.Length % PatternCatalog.PackedEntryBytes != 0)
        {
            error = $"pattern table: packed section of {packed.Length} bytes is not a whole number of {PatternCatalog.PackedEntryBytes}-byte entries";
            return null;
        }
        int occupied = packed.Length / PatternCatalog.PackedEntryBytes;
        ulong[] words = new ulong[nWords];
        long setBits = 0;
        for (int k = 0; k < nWords; k++)
        {
            words[k] = BinaryPrimitives.ReadUInt64LittleEndian(bitmap.Slice(k * 8, 8));
            setBits += BitOperations.PopCount(words[k]);
        }
        if (setBits != occupied)
        {
            error = $"pattern table: bitmap marks {setBits} occupied slots but {occupied} entries are stored";
            return null;
        }
        if (n % 64 != 0 && words[nWords - 1] >> (n % 64) != 0)
        {
            error = "pattern table: occupancy bit set past the end of the table";
            return null;
        }
        if (nSlots > ((ulong)occupied * MaxSlotsPerEntry) + SlotSlack)
        {
            error = $"pattern table: {nSlots} slots for {occupied} entries is sparser than 1/{MaxSlotsPerEntry}; generated tables are half full";
            return null;
        }
        error = null;
        return PatternCatalog.FromParts(n, words, store());
    }

    /// <summary>Write the table's three sections.</summary>
    public static void Write(PostcardWriter writer, PatternCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(catalog);
        writer.WriteUInt64((ulong)catalog.Length);
        writer.WriteBytes(catalog.BitmapBytes());
        writer.WriteBytes(catalog.PackedBytes);
    }

    /// <summary>
    /// Read the table's three sections, unpacked into an owned copy. An <see cref="Unpack"/> failure
    /// is reported as <see cref="Postcard.CustomError"/>, without its message (as tetra3rs reports
    /// it).
    /// </summary>
    public static PatternCatalog Read(ref PostcardReader reader)
    {
        ulong nSlots = reader.ReadUInt64();
        ReadOnlySpan<byte> bitmap = reader.ReadBytes();
        ReadOnlySpan<byte> packed = reader.ReadBytes();
        byte[] copy = packed.ToArray();
        return Unpack(nSlots, bitmap, copy, () => PackedStore.Owned(copy), out _)
            ?? throw Tetra3Exception.Postcard(Postcard.CustomError);
    }
}
