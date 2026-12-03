// Ported to C# from tetra3 0.14.0 (src/solver/pattern_catalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.Solver;

/// <summary>The parallel form of <see cref="MaxStarIndex()"/> (Rust's <c>parallel</c> feature).</summary>
internal sealed partial class PatternCatalog
{
    /// <summary>Entries per worker at least (one contiguous range each).</summary>
    internal const int MinEntriesPerPart = 256;

    /// <summary>
    /// <see cref="MaxStarIndex()"/> over up to <paramref name="workers"/> threads (Rust
    /// <c>chunks.par_iter().map(entry_max_index).max()</c>): each worker takes the maximum of a
    /// contiguous run of entries and the partial maxima are combined, so the result is the same.
    /// </summary>
    public uint? MaxStarIndex(int workers)
    {
        int n = _numOccupied;
        int parts = Par.Parts(n, workers, MinEntriesPerPart);
        if (parts <= 1) return MaxStarIndex();
        uint[] partial = new uint[parts];
        Par.For(parts, i =>
        {
            (int r0, int r1) = Par.Chunk(n, parts, i);
            uint max = 0;
            if (_soa)
            {
                ReadOnlySpan<uint> idx = _starIdx.Span.Slice(r0 * 4, (r1 - r0) * 4);
                foreach (uint v in idx)
                {
                    if (v > max) max = v;
                }
            }
            else
            {
                ReadOnlySpan<byte> packed = _packed.Span;
                for (int r = r0; r < r1; r++)
                {
                    uint m = EntryMaxIndex(packed.Slice(r * PackedEntryBytes, PackedEntryBytes));
                    if (m > max) max = m;
                }
            }
            partial[i] = max;
        });
        uint result = 0;
        foreach (uint m in partial) result = Math.Max(result, m);
        return result;
    }
}
