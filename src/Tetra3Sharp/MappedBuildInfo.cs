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

/// <summary>Provenance written into an T3M header.</summary>
public sealed class MappedBuildInfo
{
    /// <summary>sha256 of the source star catalog (32 bytes; all zero when unknown).</summary>
    public byte[] SourceSha256 { get; init; } = new byte[32];

    /// <summary>Version of the tetra3 algorithm the database was generated with (at most 31 ASCII bytes).</summary>
    public string Tetra3Version { get; init; } = StarDbFile.PortedTetra3Version;
}
