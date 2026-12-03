// Ported to C# from tetra3 0.14.0 (src/solver/pattern_catalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tetra3Sharp.Format;

namespace Tetra3Sharp.Solver;

/// <summary>
/// Succinct pattern hash table: occupancy bitmap + rank directory + packed entries.
/// </summary>
/// <remarks>
/// <para>
/// The table has <c>n_slots</c> slots (open addressing, quadratic probing), about half of them
/// empty by construction. Instead of a dense array with a sentinel per empty slot, it stores:
/// </para>
/// <list type="bullet">
/// <item>an occupancy bitmap, interleaved with a rank directory in 64-byte <see cref="RankBlock"/>s
/// (one running count + 448 occupancy bits), so a probe's "is slot <c>i</c> empty?" test and the
/// rank of <c>i</c> (occupied slots before it) cost one block;</item>
/// <item>the occupied entries packed in slot order, <see cref="PackedEntryBytes"/> each (four
/// <c>u32</c> star indices, <c>f32</c> largest edge, <c>u16</c> key hash; all little-endian) —
/// byte-identical to the database file's packed section (<c>pattern_wire</c>), so the table can sit
/// on the file's bytes.</item>
/// </list>
/// <para>
/// Slot <c>i</c>'s entry is packed entry <c>rank(i)</c>. Immutable once built. Generation builds it
/// with <see cref="Build(int, ReadOnlySpan{ValueTuple{ulong, PatternEntry}})"/>; a dense table (one
/// <see cref="PatternEntry"/> per slot, <see cref="PatternEntry.Empty"/> for empty slots) converts
/// with <see cref="FromDense"/> / <see cref="ToDense"/>.
/// </para>
/// <para>
/// C# differences: slot indices and counts are <c>int</c> (Rust <c>usize</c>); the probe arithmetic
/// stays wrapping <c>u64</c>. Rust's <c>Option&lt;PatternEntry&gt;</c> is <see cref="TryGet"/> (and
/// the nullable <see cref="Get"/>). Panics become exceptions with the same messages.
/// </para>
/// </remarks>
internal sealed partial class PatternCatalog : IEquatable<PatternCatalog>
{
    /// <summary>Bytes per occupied entry in the packed section.</summary>
    public const int PackedEntryBytes = 22;

    internal const int WordsPerBlock = 7;
    internal const int SlotsPerBlock = WordsPerBlock * 64;

    private readonly int _nSlots;
    private readonly SectionView<RankBlock> _blocks;

    // Entry storage, one of two forms. Managed: `_packed`, the 22-byte wire records (as Rust).
    // Sections (T3M): structure-of-arrays views in rank order, `_soa` set.
    private readonly PackedStore _packed;
    private readonly bool _soa;
    private readonly SectionView<ushort> _keyHash;
    private readonly SectionView<uint> _starIdx;
    private readonly SectionView<float> _largestEdge;
    private readonly int _numOccupied;

    // Keeps the memory the section views point into alive (the mapped file); null for managed storage.
    private readonly object? _owner;
    private byte[]? _packedCache;

    private PatternCatalog(int nSlots, RankBlock[] blocks, PackedStore packed)
    {
        _nSlots = nSlots;
        _blocks = blocks;
        _packed = packed;
        _numOccupied = packed.Length / PackedEntryBytes;
    }

    private PatternCatalog(
        int nSlots,
        SectionView<RankBlock> blocks,
        SectionView<ushort> keyHash,
        SectionView<uint> starIndices,
        SectionView<float> largestEdge,
        object? owner)
    {
        _nSlots = nSlots;
        _blocks = blocks;
        _soa = true;
        _keyHash = keyHash;
        _starIdx = starIndices;
        _largestEdge = largestEdge;
        _numOccupied = keyHash.Length;
        _owner = owner;
    }

    /// <summary>
    /// A table over T3M sections (our own; not in Rust): the precomputed rank directory and
    /// the occupied entries in rank order as structure-of-arrays (<paramref name="starIndices"/> holds
    /// four per entry). Nothing is copied. The caller (<see cref="StarDbFile"/>) has checked every
    /// relation the probe relies on; <paramref name="owner"/> keeps the memory alive.
    /// </summary>
    internal static PatternCatalog FromSections(
        int nSlots,
        SectionView<RankBlock> blocks,
        SectionView<ushort> keyHash,
        SectionView<uint> starIndices,
        SectionView<float> largestEdge,
        object? owner)
    {
        Debug.Assert(blocks.Length == DivCeil(nSlots, SlotsPerBlock), "one rank block per 448 slots");
        Debug.Assert(starIndices.Length == keyHash.Length * 4 && largestEdge.Length == keyHash.Length, "SoA sections agree");
        return new PatternCatalog(nSlots, blocks, keyHash, starIndices, largestEdge, owner);
    }

    /// <summary>The entries in rank order as structure-of-arrays (the T3M pattern sections).</summary>
    internal void CopySoA(Span<ushort> keyHash, Span<uint> starIndices, Span<float> largestEdge)
    {
        int n = NumOccupied;
        if (keyHash.Length != n || starIndices.Length != n * 4 || largestEdge.Length != n)
        {
            throw new ArgumentException("SoA destinations must hold NumOccupied entries");
        }
        if (_soa)
        {
            _keyHash.Span.CopyTo(keyHash);
            _starIdx.Span.CopyTo(starIndices);
            _largestEdge.Span.CopyTo(largestEdge);
            return;
        }
        for (int r = 0; r < n; r++)
        {
            PatternEntry e = PackedEntry(r);
            keyHash[r] = e.KeyHash;
            e.StarIndices.CopyTo(starIndices.Slice(r * 4, 4));
            largestEdge[r] = e.LargestEdge;
        }
    }

    // ── Packed entry codec (Rust `impl PatternEntry` in this file) ──

    /// <summary><c>PatternEntry::write_packed</c>: the 22-byte little-endian record.</summary>
    internal static void WritePacked(in PatternEntry entry, Span<byte> dest)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dest.Length, PackedEntryBytes, nameof(dest));
        BinaryPrimitives.WriteUInt32LittleEndian(dest, entry.StarIndex(0));
        BinaryPrimitives.WriteUInt32LittleEndian(dest[4..], entry.StarIndex(1));
        BinaryPrimitives.WriteUInt32LittleEndian(dest[8..], entry.StarIndex(2));
        BinaryPrimitives.WriteUInt32LittleEndian(dest[12..], entry.StarIndex(3));
        BinaryPrimitives.WriteSingleLittleEndian(dest[16..], entry.LargestEdge);
        BinaryPrimitives.WriteUInt16LittleEndian(dest[20..], entry.KeyHash);
    }

    /// <summary><c>PatternEntry::read_packed</c>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static PatternEntry ReadPacked(ReadOnlySpan<byte> b)
    {
        b = b[..PackedEntryBytes];
        return new PatternEntry(
            BinaryPrimitives.ReadUInt32LittleEndian(b),
            BinaryPrimitives.ReadUInt32LittleEndian(b[4..]),
            BinaryPrimitives.ReadUInt32LittleEndian(b[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(b[12..]),
            BinaryPrimitives.ReadSingleLittleEndian(b[16..]),
            BinaryPrimitives.ReadUInt16LittleEndian(b[20..]));
    }

    // ── Construction ──

    /// <summary>
    /// Insert <paramref name="items"/> (<c>(hash_index, entry)</c>, in insertion order) into a table of
    /// <paramref name="nSlots"/> slots by quadratic probing — the slot each entry lands in is the one
    /// a dense table would give it. Only the occupancy bitmap is probed, so no dense table is ever
    /// allocated.
    /// </summary>
    /// <exception cref="InvalidOperationException">"hash table is full": more items than slots (Rust panics).</exception>
    public static PatternCatalog Build(int nSlots, ReadOnlySpan<(ulong HashIndex, PatternEntry Entry)> items)
    {
        var builder = new Builder(nSlots, items.Length);
        foreach ((ulong hashIndex, PatternEntry entry) in items) builder.Add(hashIndex, entry);
        return builder.Finish();
    }

    /// <inheritdoc cref="Build(int, ReadOnlySpan{ValueTuple{ulong, PatternEntry}})"/>
    public static PatternCatalog Build(int nSlots, IEnumerable<(ulong HashIndex, PatternEntry Entry)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var builder = new Builder(nSlots, 0);
        foreach ((ulong hashIndex, PatternEntry entry) in items) builder.Add(hashIndex, entry);
        return builder.Finish();
    }

    /// <summary>
    /// Build from a dense table: one entry per slot, <see cref="PatternEntry.Empty"/> (any entry with
    /// <see cref="PatternEntry.IsEmpty"/>) for an empty slot.
    /// </summary>
    public static PatternCatalog FromDense(ReadOnlySpan<PatternEntry> slots)
    {
        ulong[] words = new ulong[DivCeil(slots.Length, 64)];
        int occupied = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty) occupied++;
        }
        byte[] packed = new byte[occupied * PackedEntryBytes];
        int o = 0;
        for (int i = 0; i < slots.Length; i++)
        {
            if (!slots[i].IsEmpty)
            {
                words[i / 64] |= 1UL << (i % 64);
                WritePacked(slots[i], packed.AsSpan(o));
                o += PackedEntryBytes;
            }
        }
        return new PatternCatalog(slots.Length, RankBlocks(words), PackedStore.Owned(packed));
    }

    /// <summary>
    /// Assemble from the wire sections: occupancy words (<c>ceil(n_slots/64)</c> of them, no bit at or
    /// past <c>n_slots</c>) and the packed entries in slot order, one per set bit. The caller has
    /// checked those relations (<c>pattern_wire::unpack</c>).
    /// </summary>
    internal static PatternCatalog FromParts(int nSlots, ReadOnlySpan<ulong> words, PackedStore packed)
    {
        Debug.Assert(words.Length == DivCeil(nSlots, 64), "word count must be ceil(n_slots / 64)");
        RankBlock[] blocks = RankBlocks(words);
        Debug.Assert(
            (blocks.Length == 0 ? 0 : (long)blocks[^1].Rank + BlockPopCount(blocks[^1])) == packed.Length / PackedEntryBytes,
            "one packed entry per set bit");
        return new PatternCatalog(nSlots, blocks, packed);
    }

    /// <summary>The equivalent dense table (one entry per slot, <see cref="PatternEntry.Empty"/> for empty slots).</summary>
    public PatternEntry[] ToDense()
    {
        var output = new PatternEntry[_nSlots];
        foreach ((int slot, PatternEntry e) in Iter()) output[slot] = e;
        return output;
    }

    // ── Queries ──

    /// <summary>Total number of slots.</summary>
    public int Length => _nSlots;

    /// <summary>Returns <c>true</c> if the table has no slots.</summary>
    public bool IsEmpty => _nSlots == 0;

    /// <summary>Number of occupied slots.</summary>
    public int NumOccupied => _numOccupied;

    /// <summary>
    /// Heap bytes held by the table (for a table sharing the database file's buffer, its packed range
    /// of that buffer). A table over native sections (a mapped T3M file) holds none.
    /// </summary>
    public long HeapBytes =>
        (_blocks.IsNative ? 0 : (long)_blocks.Length * Unsafe.SizeOf<RankBlock>())
        + (_soa ? (_keyHash.IsNative ? 0 : (long)_numOccupied * PackedEntryBytes) : _packed.Length);

    /// <summary>
    /// The entry in slot <paramref name="idx"/>; <c>false</c> if the slot is empty. Allocation-free.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">"slot {idx} past a {n}-slot table" (Rust panics).</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGet(int idx, out PatternEntry entry)
    {
        if ((uint)idx >= (uint)_nSlots) ThrowPastTheEnd(idx, _nSlots);
        ref readonly RankBlock blk = ref _blocks.Span[idx / SlotsPerBlock];
        int s = idx % SlotsPerBlock;
        int w = s / 64;
        int b = s % 64;
        if (((blk.Bits[w] >> b) & 1) == 0)
        {
            entry = default;
            return false;
        }
        entry = PackedEntry(BlockRank(in blk, w, b));
        return true;
    }

    /// <summary>The entry in slot <paramref name="idx"/>, or <c>null</c> if the slot is empty (Rust <c>get</c>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">"slot {idx} past a {n}-slot table" (Rust panics).</exception>
    public PatternEntry? Get(int idx) => TryGet(idx, out PatternEntry e) ? e : null;

    /// <summary>Occupied slots and their entries, in slot order.</summary>
    public IEnumerable<(int Slot, PatternEntry Entry)> Iter()
    {
        int r = 0;
        for (int bi = 0; bi < _blocks.Length; bi++)
        {
            for (int wi = 0; wi < WordsPerBlock; wi++)
            {
                ulong m = _blocks.Span[bi].Bits[wi];
                int wordIndex = (bi * WordsPerBlock) + wi;
                while (m != 0)
                {
                    int i = (wordIndex * 64) + BitOperations.TrailingZeroCount(m);
                    m &= m - 1;
                    yield return (i, PackedEntry(r));
                    r++;
                }
            }
        }
    }

    /// <summary>The occupied entries in slot order.</summary>
    public IEnumerable<PatternEntry> PackedEntries()
    {
        int n = NumOccupied;
        for (int r = 0; r < n; r++) yield return PackedEntry(r);
    }

    /// <summary>Largest star index of any occupied entry (<c>null</c> if none is). Sequential (the Rust <c>parallel</c> feature is not ported).</summary>
    public uint? MaxStarIndex()
    {
        if (_numOccupied == 0) return null;
        uint max = 0;
        if (_soa)
        {
            foreach (uint v in _starIdx.Span)
            {
                if (v > max) max = v;
            }
            return max;
        }
        ReadOnlySpan<byte> packed = _packed.Span;
        int n = _numOccupied;
        for (int r = 0; r < n; r++)
        {
            uint m = EntryMaxIndex(packed.Slice(r * PackedEntryBytes, PackedEntryBytes));
            if (m > max) max = m;
        }
        return max;
    }

    /// <summary>Test hook: whether the entries live in a shared buffer (a range of the T3DB buffer, or the sections of a mapped T3M file).</summary>
    internal bool SharesBuffer => _soa ? _keyHash.IsNative : _packed.IsShared;

    /// <summary>What keeps a section-backed table's memory alive (the mapped file); null otherwise.</summary>
    internal object? Owner => _owner;

    /// <summary>True for a table over T3M sections (<see cref="FromSections"/>).</summary>
    internal bool IsSectionBacked => _soa;

    /// <summary>
    /// The packed section (wire form of the occupied entries). A section-backed table encodes it on
    /// first use and keeps it (T3DB export only; never on the solve path).
    /// </summary>
    internal ReadOnlySpan<byte> PackedBytes
    {
        get
        {
            if (!_soa) return _packed.Span;
            if (_packedCache is null)
            {
                byte[] bytes = new byte[_numOccupied * PackedEntryBytes];
                for (int r = 0; r < _numOccupied; r++) WritePacked(PackedEntry(r), bytes.AsSpan(r * PackedEntryBytes));
                _packedCache = bytes;
            }
            return _packedCache;
        }
    }

    /// <summary>Occupancy bitmap as little-endian bytes, <c>ceil(n_slots/64)</c> words.</summary>
    internal byte[] BitmapBytes()
    {
        int nWords = DivCeil(_nSlots, 64);
        byte[] output = new byte[nWords * 8];
        for (int k = 0; k < nWords; k++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(k * 8), _blocks.Span[k / WordsPerBlock].Bits[k % WordsPerBlock]);
        }
        return output;
    }

    /// <summary>The rank directory (test and benchmark hook).</summary>
    internal ReadOnlySpan<RankBlock> Blocks => _blocks.Span;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private PatternEntry PackedEntry(int r)
    {
        if (_soa)
        {
            ReadOnlySpan<uint> s = _starIdx.Span.Slice(r * 4, 4);
            return new PatternEntry(s[0], s[1], s[2], s[3], _largestEdge.Span[r], _keyHash.Span[r]);
        }
        return ReadPacked(_packed.Span.Slice(r * PackedEntryBytes, PackedEntryBytes));
    }

    // ── Equality (Rust derived PartialEq: n_slots, blocks, packed bytes) ──

    public bool Equals(PatternCatalog? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (_nSlots != other._nSlots || !_blocks.Span.SequenceEqual(other._blocks.Span)) return false;
        if (!_soa && !other._soa) return _packed.Equals(other._packed);
        // Either side is section-backed: compare the entries as the packed bytes would (floats by bits).
        if (_numOccupied != other._numOccupied) return false;
        for (int r = 0; r < _numOccupied; r++)
        {
            PatternEntry a = PackedEntry(r);
            PatternEntry b = other.PackedEntry(r);
            if (!a.StarIndices.SequenceEqual(b.StarIndices)
                || BitConverter.SingleToUInt32Bits(a.LargestEdge) != BitConverter.SingleToUInt32Bits(b.LargestEdge)
                || a.KeyHash != b.KeyHash)
            {
                return false;
            }
        }
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as PatternCatalog);

    public override int GetHashCode() => HashCode.Combine(_nSlots, _numOccupied);

    public override string ToString() =>
        _soa
            ? $"PatternCatalog {{ n_slots: {_nSlots}, blocks: {_blocks.Length}, sections: {_numOccupied} entries }}"
            : $"PatternCatalog {{ n_slots: {_nSlots}, blocks: {_blocks.Length}, packed: {_packed} }}";

    // ── Helpers ──

    private static int DivCeil(int a, int b) => (a + b - 1) / b;

    private static void ThrowPastTheEnd(int idx, int nSlots) =>
        throw new ArgumentOutOfRangeException(nameof(idx), idx, $"slot {idx} past a {nSlots}-slot table");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint EntryMaxIndex(ReadOnlySpan<byte> b)
    {
        uint u0 = BinaryPrimitives.ReadUInt32LittleEndian(b);
        uint u4 = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
        uint u8 = BinaryPrimitives.ReadUInt32LittleEndian(b[8..]);
        uint u12 = BinaryPrimitives.ReadUInt32LittleEndian(b[12..]);
        return Math.Max(Math.Max(u0, u4), Math.Max(u8, u12));
    }

    /// <summary>Occupied slots before bit <paramref name="b"/> of word <paramref name="w"/> of <paramref name="blk"/>, plus earlier blocks.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int BlockRank(in RankBlock blk, int w, int b)
    {
        int below = 0;
        for (int i = 0; i < w; i++) below += BitOperations.PopCount(blk.Bits[i]);
        return (int)blk.Rank + below + BitOperations.PopCount(blk.Bits[w] & ((1UL << b) - 1));
    }

    private static int RankOf(RankBlock[] blocks, int slot)
    {
        int s = slot % SlotsPerBlock;
        return BlockRank(in blocks[slot / SlotsPerBlock], s / 64, s % 64);
    }

    private static long BlockPopCount(in RankBlock blk)
    {
        long n = 0;
        for (int i = 0; i < WordsPerBlock; i++) n += BitOperations.PopCount(blk.Bits[i]);
        return n;
    }

    /// <summary>Group occupancy words into rank blocks.</summary>
    private static RankBlock[] RankBlocks(ReadOnlySpan<ulong> words)
    {
        var blocks = new RankBlock[DivCeil(words.Length, WordsPerBlock)];
        ulong acc = 0;
        for (int bi = 0; bi < blocks.Length; bi++)
        {
            ReadOnlySpan<ulong> ws = words.Slice(bi * WordsPerBlock, Math.Min(WordsPerBlock, words.Length - (bi * WordsPerBlock)));
            ref RankBlock blk = ref blocks[bi];
            blk.Rank = acc;
            for (int i = 0; i < ws.Length; i++)
            {
                blk.Bits[i] = ws[i];
                acc += (ulong)BitOperations.PopCount(ws[i]);
            }
        }
        return blocks;
    }

    /// <summary>First free slot on <paramref name="hashIndex"/>'s quadratic-probe sequence.</summary>
    private static int ProbeFree(ulong[] words, ulong hashIndex, ulong nSlots)
    {
        // Like the Rust `for c in 0u64..`, this does not terminate if the probe sequence never
        // reaches a free slot.
        for (ulong c = 0; ; c++)
        {
            int i = (int)(unchecked(hashIndex + (c * c)) % nSlots);
            if (((words[i / 64] >> (i % 64)) & 1) == 0) return i;
        }
    }

    /// <summary>The body of <c>build</c>, shared by the span and enumerable overloads.</summary>
    private struct Builder
    {
        private readonly int _nSlots;
        private readonly ulong[] _words;
        private readonly List<int> _slots;
        private readonly List<PatternEntry> _entries;

        public Builder(int nSlots, int capacity)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(nSlots);
            _nSlots = nSlots;
            _words = new ulong[DivCeil(nSlots, 64)];
            _slots = new List<int>(capacity);
            _entries = new List<PatternEntry>(capacity);
        }

        public readonly void Add(ulong hashIndex, in PatternEntry entry)
        {
            if (_slots.Count >= _nSlots) throw new InvalidOperationException("hash table is full");
            int slot = ProbeFree(_words, hashIndex, (ulong)_nSlots);
            _words[slot / 64] |= 1UL << (slot % 64);
            _slots.Add(slot);
            _entries.Add(entry);
        }

        public readonly PatternCatalog Finish()
        {
            RankBlock[] blocks = RankBlocks(_words);
            byte[] packed = new byte[_entries.Count * PackedEntryBytes];
            for (int k = 0; k < _slots.Count; k++)
            {
                int o = RankOf(blocks, _slots[k]) * PackedEntryBytes;
                WritePacked(_entries[k], packed.AsSpan(o, PackedEntryBytes));
            }
            return new PatternCatalog(_nSlots, blocks, PackedStore.Owned(packed));
        }
    }
}
