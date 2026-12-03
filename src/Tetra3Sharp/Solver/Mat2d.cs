// Ported to C# from tetra3 0.14.0 (src/solver/wcs_refine.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A 2×2 f64 matrix <c>[[A00, A01], [A10, A11]]</c> (the WCS CD matrix).</summary>
internal readonly record struct Mat2d(double A00, double A01, double A10, double A11);
