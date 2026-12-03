using System.Text.Json.Serialization;

namespace Tetra3Sharp;

/// <summary>
/// Source-generated System.Text.Json metadata for the result types (AOT- and trim-safe). The JSON is
/// what serde_json writes for tetra3's own types: snake_case field names, <c>{"Ok": …}</c> /
/// <c>{"Err": …}</c> for <see cref="SolveResult"/>, <c>"None"</c> / <c>{"Radial": …}</c> /
/// <c>{"Polynomial": …}</c> for a camera model's distortion, and <c>null</c> for non-finite floats.
/// </summary>
/// <example><code>
/// string json = JsonSerializer.Serialize(result, Tetra3JsonContext.Default.SolveResult);
/// SolveResult back = JsonSerializer.Deserialize(json, Tetra3JsonContext.Default.SolveResult);
/// </code></example>
[JsonSerializable(typeof(SolveResult))]
[JsonSerializable(typeof(Centroid))]
[JsonSerializable(typeof(Centroid[]))]
[JsonSerializable(typeof(CameraModel))]
[JsonSerializable(typeof(CalibrateResult))]
[JsonSerializable(typeof(ExtractionResult))]
public sealed partial class Tetra3JsonContext : JsonSerializerContext
{
}
