using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Format;

/// <summary>
/// An open T3M database: the mapping (or pinned buffer) and the <see cref="SolverDatabase"/> whose
/// star catalog and pattern table are views over it. Dispose to unmap; afterwards the views throw
/// <see cref="ObjectDisposedException"/> (disposing while another thread is still reading is not
/// supported). Without <see cref="Dispose"/> the mapping lives until the process ends.
/// </summary>
internal sealed unsafe class MappedStarDb : IDisposable
{
    private readonly MemoryMappedFile? _file;
    private readonly MemoryMappedViewAccessor? _view;
    private readonly byte[]? _buffer;
    private SolverDatabase? _database;
    private SectionView<float> _x;
    private SectionView<float> _y;
    private SectionView<float> _z;
    private bool _disposed;

    internal MappedStarDb(MemoryMappedFile? file, MemoryMappedViewAccessor? view, byte[]? buffer)
    {
        _file = file;
        _view = view;
        _buffer = buffer;
    }

    /// <summary>The database (views over this mapping).</summary>
    public SolverDatabase Database
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _database!;
        }
    }

    /// <summary>The decoded header.</summary>
    public MappedDatabaseHeader Header { get; internal set; } = new();

    /// <summary>True when the database is a memory map of a file (<see cref="StarDbFile.Open"/>), false for a pinned in-memory image.</summary>
    public bool IsFileMapping => _view is not null;

    /// <summary>Star unit vector X, structure-of-arrays, brightness order.</summary>
    public ReadOnlySpan<float> StarX => _x.Span;

    /// <summary>Star unit vector Y.</summary>
    public ReadOnlySpan<float> StarY => _y.Span;

    /// <summary>Star unit vector Z.</summary>
    public ReadOnlySpan<float> StarZ => _z.Span;

    /// <summary>True once <see cref="Dispose"/> has run; the views over this mapping then refuse access.</summary>
    internal bool IsDisposed => _disposed;

    internal void Attach(SolverDatabase db)
    {
        _database = db;
        db.AttachMapping(this);
    }

    internal void SetVectors(SectionView<float> x, SectionView<float> y, SectionView<float> z)
    {
        _x = x;
        _y = y;
        _z = z;
    }

    public void Dispose()
    {
        if (_disposed) return;
        // Every view over this mapping checks the flag before building a span, so a database,
        // catalog or pattern table kept past this point throws ObjectDisposedException.
        Volatile.Write(ref _disposed, true);
        if (_view is not null)
        {
            _view.SafeMemoryMappedViewHandle.ReleasePointer();
            _view.Dispose();
        }
        _file?.Dispose();
        GC.KeepAlive(_buffer);
    }
}
