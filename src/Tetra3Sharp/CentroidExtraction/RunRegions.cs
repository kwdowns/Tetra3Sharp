// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/runs.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// The run-length connected-region core shared by both extraction paths (Rust <c>RunRegions</c> +
/// <c>Sweep</c>), with every list kept between frames: the runs in creation (row-major) order,
/// each run's dense region id (first-appearance order), the region count, and the
/// <see cref="GroupByRegion"/> output. Buffers only grow, so a warmed-up instance allocates nothing.
/// </summary>
internal sealed class RunRegions
{
    private Run[] _runs;
    private uint[] _parents;
    private uint[] _regionOfRun;
    private uint[] _idOfRoot;
    private uint[] _offsets;
    private uint[] _cursor;
    private uint[] _order;
    private int _count;
    private int _prevStart;
    private int _curStart;

    public RunRegions(int initialRuns = 1024)
    {
        initialRuns = Math.Max(initialRuns, 16);
        _runs = new Run[initialRuns];
        _parents = new uint[initialRuns];
        _regionOfRun = new uint[initialRuns];
        _idOfRoot = new uint[initialRuns];
        _order = new uint[initialRuns];
        _offsets = new uint[initialRuns + 1];
        _cursor = new uint[initialRuns + 1];
    }

    /// <summary>Number of runs.</summary>
    public int RunCount => _count;

    /// <summary>Number of regions (valid after <see cref="Finish"/>).</summary>
    public int NRegions { get; private set; }

    /// <summary>The runs, row-major.</summary>
    public ReadOnlySpan<Run> Runs => _runs.AsSpan(0, _count);

    /// <summary>Each run's region id (valid after <see cref="Finish"/>).</summary>
    public ReadOnlySpan<uint> RegionOfRun => _regionOfRun.AsSpan(0, _count);

    /// <summary><see cref="GroupByRegion"/> output: region k's runs are <c>Order[Offsets[k]..Offsets[k+1]]</c>.</summary>
    public ReadOnlySpan<uint> Offsets => _offsets.AsSpan(0, NRegions + 1);

    /// <summary><see cref="GroupByRegion"/> output: run indices grouped by region, ascending within a region.</summary>
    public ReadOnlySpan<uint> Order => _order.AsSpan(0, _count);

    /// <summary>Region <paramref name="k"/>'s run indices (after <see cref="GroupByRegion"/>).</summary>
    public ReadOnlySpan<uint> RegionRuns(int k) =>
        _order.AsSpan((int)_offsets[k], (int)(_offsets[k + 1] - _offsets[k]));

    // ── Sweep (union-find over runs) ──

    /// <summary>Start a fresh sweep (Rust <c>Sweep::new</c>), keeping the buffers.</summary>
    public void Reset()
    {
        _count = 0;
        _prevStart = 0;
        _curStart = 0;
        NRegions = 0;
    }

    /// <summary>Append the run <c>c0..=c1</c> of <paramref name="row"/>; rows in order, runs left to right.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PushRun(int row, int c0, int c1)
    {
        if (_count == _runs.Length) Grow();
        uint label = (uint)_count;
        _parents[_count] = label;
        _runs[_count] = new Run((uint)row, (uint)c0, (uint)c1);
        _count++;
    }

    /// <summary>Merge the current row's runs with 8-connected runs of the previous row, then make it the previous row.</summary>
    public void EndRow()
    {
        int end = _count;
        MergeRows(_parents, _runs, _curStart, end, _prevStart, _curStart);
        _prevStart = _curStart;
        _curStart = end;
    }

    /// <summary>Where the previous row's runs begin (used by the banded stitcher).</summary>
    internal int PrevStart => _prevStart;

    /// <summary>Resolve roots and compact them to dense region ids in first-appearance (row-major) order.</summary>
    public void Finish()
    {
        uint[] idOfRoot = _idOfRoot;
        idOfRoot.AsSpan(0, _count).Fill(uint.MaxValue);
        int nRegions = 0;
        for (int i = 0; i < _count; i++)
        {
            int root = (int)Find(_parents, (uint)i);
            if (idOfRoot[root] == uint.MaxValue)
            {
                idOfRoot[root] = (uint)nRegions;
                nRegions++;
            }
            _regionOfRun[i] = idOfRoot[root];
        }
        NRegions = nRegions;
    }

    /// <summary>
    /// Group runs by region (counting sort): fills <see cref="Offsets"/> and <see cref="Order"/>,
    /// region k's runs being the ascending, hence row-major, run indices
    /// <c>Order[Offsets[k]..Offsets[k+1]]</c>.
    /// </summary>
    public void GroupByRegion()
    {
        int n = NRegions;
        if (_offsets.Length < n + 1)
        {
            _offsets = new uint[n + 1];
            _cursor = new uint[n + 1];
        }
        Span<uint> counts = _offsets.AsSpan(0, n + 1);
        counts.Clear();
        for (int i = 0; i < _count; i++) counts[(int)_regionOfRun[i] + 1]++;
        for (int k = 1; k < counts.Length; k++) counts[k] += counts[k - 1];
        Span<uint> cursor = _cursor.AsSpan(0, n + 1);
        counts.CopyTo(cursor);
        for (int i = 0; i < _count; i++)
        {
            uint reg = _regionOfRun[i];
            _order[(int)cursor[(int)reg]] = (uint)i;
            cursor[(int)reg]++;
        }
    }

    /// <summary>Pixel count and bounding box of the region whose run indices are <paramref name="regionRuns"/>.</summary>
    public RegionExtent Extent(ReadOnlySpan<uint> regionRuns)
    {
        var e = new RegionExtent { NPix = 0, MinRow = int.MaxValue, MaxRow = 0, MinCol = int.MaxValue, MaxCol = 0 };
        Run[] runs = _runs;
        foreach (uint i in regionRuns)
        {
            Run run = runs[(int)i];
            e.NPix += run.Len;
            e.MinRow = Math.Min(e.MinRow, (int)run.Row);
            e.MaxRow = Math.Max(e.MaxRow, (int)run.Row);
            e.MinCol = Math.Min(e.MinCol, (int)run.C0);
            e.MaxCol = Math.Max(e.MaxCol, (int)run.C1);
        }
        return e;
    }

    /// <summary>
    /// Appends another sweep's runs with labels offset by the current run count, then merges
    /// <c>[off, off + firstLen)</c> with the given previous-row range (the banded stitcher).
    /// </summary>
    internal void AppendBand(RunRegions band, int firstLen, ref int prevLastStart, ref int prevLastEnd)
    {
        int off = _count;
        while (_runs.Length < off + band._count) Grow();
        band._runs.AsSpan(0, band._count).CopyTo(_runs.AsSpan(off));
        for (int i = 0; i < band._count; i++) _parents[off + i] = band._parents[i] + (uint)off;
        _count = off + band._count;
        MergeRows(_parents, _runs, off, off + firstLen, prevLastStart, prevLastEnd);
        prevLastStart = off + band._prevStart;
        prevLastEnd = _count;
    }

    private void Grow()
    {
        int n = _runs.Length * 2;
        Array.Resize(ref _runs, n);
        Array.Resize(ref _parents, n);
        _regionOfRun = new uint[n];
        _idOfRoot = new uint[n];
        _order = new uint[n];
    }

    /// <summary>
    /// Union every current-row run (<c>[curStart, curEnd)</c>) with each 8-connected previous-row
    /// run (<c>[prevStart, prevEnd)</c>); each row is column-sorted, so a two-pointer sweep finds all overlaps.
    /// </summary>
    private static void MergeRows(uint[] parents, Run[] runs, int curStart, int curEnd, int prevStart, int prevEnd)
    {
        int i = curStart;
        int j = prevStart;
        while (i < curEnd && j < prevEnd)
        {
            uint cs = runs[i].C0, ce = runs[i].C1;
            uint ps = runs[j].C0, pe = runs[j].C1;
            if (ce + 1 < ps)
            {
                i++; // current run ends left of (and not adjacent to) prev
            }
            else if (pe + 1 < cs)
            {
                j++; // prev run ends left of current
            }
            else
            {
                Union(parents, (uint)i, (uint)j);
                if (ce < pe) i++;
                else j++;
            }
        }
    }

    /// <summary>Union-find root with path halving.</summary>
    private static uint Find(uint[] parents, uint x)
    {
        while (parents[x] != x)
        {
            uint p = parents[x];
            parents[x] = parents[p]; // halve
            x = parents[x];
        }
        return x;
    }

    /// <summary>Link the roots of two labels (the current-row root goes under the previous-row root).</summary>
    private static void Union(uint[] parents, uint a, uint b)
    {
        uint ra = Find(parents, a);
        uint rb = Find(parents, b);
        if (ra != rb) parents[ra] = rb;
    }
}
