// Ported to C# from tetra3 0.14.0 (src/solver/combinations.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Solver;

/// <summary>
/// Breadth-first combination iterator: yields k-combinations from a list of items ordered by the
/// sum of selected indices.
/// </summary>
/// <remarks>
/// <para>
/// Since the input items are sorted brightest-first (lowest index = brightest), this naturally
/// prioritizes combinations involving the brightest stars, matching tetra3's
/// <c>breadth_first_combinations</c>.
/// </para>
/// <para>
/// Order: tetra3 pops a min-heap keyed by (index sum, positions) and dedups with a hash set. Every
/// combination except the first has a predecessor with a smaller sum (one position decremented)
/// that pushes it before it can be the heap minimum, so the pop order is simply every
/// k-combination of positions sorted by sum, then lexicographically by position. This class
/// enumerates that order directly: within a sum, the next combination is the lexicographic
/// successor with the same sum; past the last one, the first combination of the next sum.
/// </para>
/// <para>
/// C# differences: <c>K</c> is a constructor argument in 1..4 (Rust: a const generic; the crate uses
/// 3 in tests and 4 in code), the item count is limited to 65 536 (as tetra3's packed 16-bit
/// positions), and there is no heap or set: the state is the current combination, so how far a
/// search enumerates never changes the memory it uses. <see cref="Reset"/> reuses the item copy.
/// </para>
/// </remarks>
internal sealed class BreadthFirstCombinations
{
    /// <summary>Largest supported <c>K</c>.</summary>
    public const int MaxK = 4;

    /// <summary>Largest supported number of items (tetra3 packs positions in 16 bits).</summary>
    public const int MaxItems = 1 << 16;

    private readonly int _k;
    private readonly int[] _pos = new int[MaxK];
    private int[] _items = [];
    private int _n;
    private long _sum;
    private long _maxSum;
    private bool _started;
    private bool _done;

    /// <summary>An iterator with no items; call <see cref="Reset"/> to start one.</summary>
    public BreadthFirstCombinations(int k)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(k, MaxK);
        _k = k;
        _done = true;
    }

    /// <summary>
    /// <c>BreadthFirstCombinations::&lt;K&gt;::new(items)</c>: create a new iterator yielding
    /// <paramref name="k"/>-combinations from <paramref name="items"/>, which should be sorted in
    /// priority order (e.g. brightest star indices first).
    /// </summary>
    public BreadthFirstCombinations(int k, ReadOnlySpan<int> items)
        : this(k)
    {
        Reset(items);
    }

    /// <summary>The combination size.</summary>
    public int K => _k;

    /// <summary>Makes room for <paramref name="items"/> items, so a later <see cref="Reset"/> with no more than that never allocates.</summary>
    public void Reserve(int items)
    {
        if (_items.Length < items) _items = new int[Math.Max(items, 2 * _items.Length)];
    }

    /// <summary>Restart on <paramref name="items"/>, reusing this instance's storage.</summary>
    public void Reset(ReadOnlySpan<int> items)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(items.Length, MaxItems, nameof(items));
        Reserve(items.Length);
        items.CopyTo(_items);
        _n = items.Length;
        _started = false;
        _done = _n < _k;
        // Largest position sum: the last K positions.
        _maxSum = 0;
        for (int j = 0; j < _k; j++) _maxSum += _n - 1 - j;
    }

    /// <summary>
    /// <c>Iterator::next</c>: writes the next combination (items, not positions) into the first
    /// <see cref="K"/> elements of <paramref name="combo"/> and returns <c>true</c>, or returns
    /// <c>false</c> when the combinations are exhausted.
    /// </summary>
    public bool MoveNext(Span<int> combo)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(combo.Length, _k, nameof(combo));
        if (_done) return false;
        if (!_started)
        {
            // The first combination: positions [0, 1, ..., K-1].
            _started = true;
            _sum = 0;
            for (int i = 0; i < _k; i++)
            {
                _pos[i] = i;
                _sum += i;
            }
        }
        else if (!NextWithSameSum())
        {
            // Every combination of this sum is done: the lexicographically first of the next sum
            // (every sum between the smallest and the largest has one).
            if (++_sum > _maxSum)
            {
                _done = true;
                return false;
            }
            Fill(0, -1, _sum);
        }

        // Map positional indices to actual items.
        for (int j = 0; j < _k; j++) combo[j] = _items[_pos[j]];
        return true;
    }

    /// <summary>
    /// Advance to the lexicographic successor with the same position sum: the rightmost position
    /// (short of the last) that can grow while the tail still completes the sum takes its smallest
    /// such value, and the tail is refilled with the smallest completion.
    /// </summary>
    private bool NextWithSameSum()
    {
        long prefix = 0;
        for (int j = 0; j < _k - 1; j++) prefix += _pos[j];
        for (int i = _k - 2; i >= 0; i--)
        {
            prefix -= _pos[i];
            long remaining = _sum - prefix; // positions i..K-1 sum to this
            int tail = _k - 1 - i;          // positions after i
            long v = Math.Max(_pos[i] + 1, remaining - MaxTailSum(tail));
            // The smallest tail after v (v+1, ..., v+tail) must still fit the sum.
            if ((v * (tail + 1)) + ((long)tail * (tail + 1) / 2) <= remaining)
            {
                _pos[i] = (int)v;
                Fill(i + 1, (int)v, remaining - v);
                return true;
            }
        }
        return false;
    }

    /// <summary>Lexicographically smallest strictly increasing positions <c>from..K-1</c>, all above <paramref name="prev"/>, summing to <paramref name="remaining"/> (the caller guarantees one exists).</summary>
    private void Fill(int from, int prev, long remaining)
    {
        for (int i = from; i < _k; i++)
        {
            int tail = _k - 1 - i;
            long v = Math.Max(prev + 1, remaining - MaxTailSum(tail));
            _pos[i] = (int)v;
            remaining -= v;
            prev = (int)v;
        }
    }

    /// <summary>Sum of the <paramref name="count"/> largest positions.</summary>
    private long MaxTailSum(int count) => ((long)count * _n) - ((long)count * (count + 1) / 2);
}
