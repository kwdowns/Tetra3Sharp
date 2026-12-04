using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>
/// Samples background-subtracted values relative to an integer peak, as a
/// struct so nothing allocates per region.
/// </summary>
internal interface IPeakSampler
{
    double V(int dy, int dx);
}
