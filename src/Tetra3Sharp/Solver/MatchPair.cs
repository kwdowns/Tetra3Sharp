// Ported to C# from tetra3 0.14.0 (src/solver/matching.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Numerics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Numerics;
using Tetra3Sharp.Scratch;

namespace Tetra3Sharp.Solver;

/// <summary>A match <c>(point_idx, catalog_star_idx)</c>.</summary>
internal readonly record struct MatchPair(int Point, int Cat);
