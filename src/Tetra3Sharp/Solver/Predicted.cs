using System.Numerics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A predicted catalog position <c>(catalog_star_idx, x, y)</c>.</summary>
internal readonly record struct Predicted<T>(int CatIdx, T X, T Y);
