using System.Diagnostics.CodeAnalysis;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>A 3-vector of f64 (used for the observer velocity, km/s, ICRS).</summary>
public readonly record struct Vector3D(double X, double Y, double Z);
