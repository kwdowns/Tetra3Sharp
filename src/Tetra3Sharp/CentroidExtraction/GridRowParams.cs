using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp.CentroidExtraction;

/// <summary>Row-constant half of the background interpolation: the two grid rows and the (extrapolating) weight.</summary>
internal readonly record struct GridRowParams(int By0, int By1, float Fy);
