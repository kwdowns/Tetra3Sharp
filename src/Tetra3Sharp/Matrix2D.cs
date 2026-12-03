// Ported to C# from tetra3 0.14.0 (src/solver/wcs_refine.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

using Tetra3Sharp.Catalogs;
using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>A 2×2 f64 matrix <c>[[A00, A01], [A10, A11]]</c> (the WCS CD matrix).</summary>
public readonly record struct Matrix2D(double A00, double A01, double A10, double A11);
