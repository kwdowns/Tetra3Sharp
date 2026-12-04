using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// Samples background-subtracted values relative to an integer peak (Rust's <c>v(dy, dx)</c>
/// closures, as a struct so nothing allocates per region).
/// </summary>
internal interface IPeakSampler
{
    double V(int dy, int dx);
}
