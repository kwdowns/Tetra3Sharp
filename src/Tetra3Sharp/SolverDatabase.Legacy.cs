// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

public sealed partial class SolverDatabase
{
    /// <summary>
    /// Smallest postcard encoding of a v1 <c>PatternEntry</c>: four <c>u32</c> varints, an <c>f32</c>,
    /// and two <c>u16</c> varints.
    /// </summary>
    private const int MinV1EntryBytes = 4 + 4 + 1 + 1;

    /// <summary>
    /// The format-1 pattern table (<c>PatternCatalogV1 { entries: Vec&lt;PatternEntry&gt; }</c>): the
    /// derived <c>Deserialize</c> of a dense table, one entry per slot, empty slots included. Each entry
    /// is <c>star_indices: [u32; 4]</c>, <c>largest_edge: f32</c>, <c>key_hash: u16</c> and the explicit
    /// <c>_pad: u16</c> (read and dropped). Rust converts it with <c>PatternCatalog::from_dense</c>.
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
        uint i0 = r.ReadU32();
        uint i1 = r.ReadU32();
        uint i2 = r.ReadU32();
        uint i3 = r.ReadU32();
        float largestEdge = r.ReadF32();
        ushort keyHash = r.ReadU16();
        _ = r.ReadU16(); // _pad
        return new PatternEntry(i0, i1, i2, i3, largestEdge, keyHash);
    }
}
