using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Solver;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp;

/// <summary>The decoded fixed header of an T3M file.</summary>
public sealed class MappedDatabaseHeader
{
    public uint Version { get; init; }

    public uint Flags { get; init; }

    public long FileLength { get; init; }

    public byte[] SourceSha256 { get; init; } = [];

    public string Tetra3Version { get; init; } = "";

    public int NumStars { get; init; }

    public uint Nside { get; init; }

    public uint NLat { get; init; }

    public uint NLon { get; init; }

    public int NumSlots { get; init; }

    /// <summary>Largest star index of any pattern entry; <see cref="uint.MaxValue"/> when there are no patterns.</summary>
    public uint MaxStarIndex { get; init; }

    public DatabaseProperties Props { get; init; } = new();

    /// <summary>The section table: (id, element size, offset, count), in file order of the table.</summary>
    public IReadOnlyList<(MappedSection Id, uint ElementSize, long Offset, long Count)> Sections { get; init; } = [];
}
