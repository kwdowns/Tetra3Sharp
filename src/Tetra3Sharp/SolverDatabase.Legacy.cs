using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

public sealed partial class SolverDatabase
{
    /// <summary>
    /// Smallest postcard encoding of a format-1 pattern entry: four <see cref="uint"/> varints, a
    /// <see cref="float"/>, and two <see cref="ushort"/> varints.
    /// </summary>
    private const int MinV1EntryBytes = 4 + 4 + 1 + 1;

    /// <summary>
    /// The format-1 pattern table: a dense table as a sequence of entries, one per slot, empty slots
    /// included. Each entry is four <see cref="uint"/> star indices, a <see cref="float"/> largest
    /// edge, a <see cref="ushort"/> key hash and a <see cref="ushort"/> pad (read and dropped). It is
    /// converted with <see cref="PatternCatalog.FromDense"/>.
    /// </summary>
    /// <remarks>
    /// Format 1 was written by tetra3 0.13 and earlier (pre-0.13 files carry no header at all) and is
    /// deprecated in 0.14. Its other fields have the current layout.
    /// </remarks>
    private static PatternEntry[] ReadDensePatternTableV1(ref PostcardReader r)
    {
        int n = r.ReadSeqLength(MinV1EntryBytes);
        if (n < 0) FailOverlongSeq(ref r, ReadPatternEntryV1);
        var entries = new PatternEntry[n];
        for (int i = 0; i < entries.Length; i++) entries[i] = ReadPatternEntryV1(ref r);
        return entries;
    }

    private static PatternEntry ReadPatternEntryV1(ref PostcardReader r)
    {
        uint i0 = r.ReadUInt32();
        uint i1 = r.ReadUInt32();
        uint i2 = r.ReadUInt32();
        uint i3 = r.ReadUInt32();
        float largestEdge = r.ReadSingle();
        ushort keyHash = r.ReadUInt16();
        _ = r.ReadUInt16(); // _pad
        return new PatternEntry(i0, i1, i2, i3, largestEdge, keyHash);
    }
}
