// Ported to C# from tetra3 0.14.0 (src/distortion/fit.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Distortions;

/// <summary>
/// <c>MatchedPoint</c>: one matched observation — the observed (distorted) centroid and the ideal
/// (pinhole-projected) catalogue position, both in pixels from the image centre.
/// </summary>
internal readonly record struct MatchedPoint(double XObs, double YObs, double XIdeal, double YIdeal);
