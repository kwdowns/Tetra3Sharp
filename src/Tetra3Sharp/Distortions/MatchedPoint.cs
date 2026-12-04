namespace Tetra3Sharp.Distortions;

/// <summary>
/// <c>MatchedPoint</c>: one matched observation — the observed (distorted) centroid and the ideal
/// (pinhole-projected) catalogue position, both in pixels from the image centre.
/// </summary>
internal readonly record struct MatchedPoint(double XObs, double YObs, double XIdeal, double YIdeal);
