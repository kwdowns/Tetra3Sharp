using System.Diagnostics.CodeAnalysis;

namespace Tetra3Sharp;

/// <summary>A 3-vector of double (used for the observer velocity, km/s, ICRS).</summary>
public readonly record struct Vector3D(double X, double Y, double Z);
