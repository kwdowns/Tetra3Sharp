using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Tetra3Sharp.Solver;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp;

/// <summary>Section ids of a T3M v1 file.</summary>
public enum MappedSection : uint
{
    /// <summary>Star unit vector X (float[n_stars]).</summary>
    StarX = 1,

    /// <summary>Star unit vector Y (float[n_stars]).</summary>
    StarY = 2,

    /// <summary>Star unit vector Z (float[n_stars]).</summary>
    StarZ = 3,

    /// <summary>Catalog id (long[n_stars]).</summary>
    StarId = 4,

    /// <summary>Magnitude (float[n_stars]).</summary>
    StarMag = 5,

    /// <summary>Right ascension, radians (float[n_stars]).</summary>
    StarRa = 6,

    /// <summary>Declination, radians (float[n_stars]).</summary>
    StarDec = 7,

    /// <summary>Grid CSR cell offsets (uint[n_lat·n_lon + 1]).</summary>
    CellOffsets = 8,

    /// <summary>Grid CSR star indices (uint[n_stars]).</summary>
    CellStars = 9,

    /// <summary>Pattern occupancy bitmap with its precomputed rank directory (64-byte blocks, ceil(n_slots/448)).</summary>
    PatternRank = 10,

    /// <summary>16-bit key hash per occupied slot, rank order (ushort[num_patterns]).</summary>
    PatKeyHash = 11,

    /// <summary>Four star indices per occupied slot, rank order (uint×4 [num_patterns]).</summary>
    PatStars = 12,

    /// <summary>Largest edge angle per occupied slot, rank order (float[num_patterns]).</summary>
    PatLargestEdge = 13,
}
