namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// Synthetic CPU contention for allocation tests: one spinning thread per core, plus one that
/// allocates steadily so collections run while the measured thread works. Wall-clock limits then
/// trip at other points of a search than on an idle machine, as when test suites run in parallel.
/// </summary>
internal sealed class Contention : IDisposable
{
    private readonly Thread[] _threads;
    private volatile bool _stop;

    public Contention()
    {
        _threads = new Thread[Math.Max(2, Environment.ProcessorCount)];
        for (int i = 0; i < _threads.Length; i++)
        {
            bool allocate = i == 0;
            _threads[i] = new Thread(() => Burn(allocate)) { IsBackground = true, Name = "contention" };
            _threads[i].Start();
        }
    }

    public void Dispose()
    {
        _stop = true;
        foreach (Thread t in _threads) t.Join();
    }

    private void Burn(bool allocate)
    {
        ulong x = 0x9E37_79B9_7F4A_7C15UL;
        object? keep = null;
        while (!_stop)
        {
            if (allocate)
            {
                keep = new byte[4096 + (int)(x & 0xFFF)];
            }
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
        }
        GC.KeepAlive(keep);
        GC.KeepAlive(x);
    }
}
