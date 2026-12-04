using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tetra3Sharp.Serialization;

/// <summary>
/// <see cref="ExtractionResult"/> with the field names of tetra3rs's centroid extraction result
/// (which tetra3rs itself does not serialize): <c>{"centroids", "image_width", "image_height",
/// "background_mean", "background_sigma", "threshold", "num_blobs_raw"}</c>.
/// </summary>
internal sealed class ExtractionResultJsonConverter : JsonConverter<ExtractionResult>
{
    private static readonly CentroidJsonConverter CentroidConverter = new();

    public override ExtractionResult Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var centroids = new List<Centroid>();
        int w = 0, h = 0, raw = 0;
        float mean = float.NaN, sigma = float.NaN, threshold = float.NaN;
        bool hasCentroids = false;
        JsonFormat.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "centroids":
                    r.Read();
                    JsonFormat.Expect(ref r, JsonTokenType.StartArray);
                    while (r.Read() && r.TokenType != JsonTokenType.EndArray) centroids.Add(CentroidConverter.Read(ref r, typeof(Centroid), options));
                    hasCentroids = true;
                    return true;
                case "image_width": r.Read(); w = r.GetInt32(); return true;
                case "image_height": r.Read(); h = r.GetInt32(); return true;
                case "background_mean": mean = JsonFormat.ReadSingle(ref r); return true;
                case "background_sigma": sigma = JsonFormat.ReadSingle(ref r); return true;
                case "threshold": threshold = JsonFormat.ReadSingle(ref r); return true;
                case "num_blobs_raw": r.Read(); raw = r.GetInt32(); return true;
                default: return false;
            }
        });
        if (!hasCentroids) throw JsonFormat.Missing("ExtractionResult", "centroids");
        var stats = new CentroidExtractionStats(w, h, mean, sigma, threshold, raw, centroids.Count);
        return new ExtractionResult([.. centroids], stats);
    }

    public override void Write(Utf8JsonWriter writer, ExtractionResult value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WriteStartArray("centroids");
        foreach (Centroid c in value.Centroids) CentroidConverter.Write(writer, c, options);
        writer.WriteEndArray();
        writer.WriteNumber("image_width", value.ImageWidth);
        writer.WriteNumber("image_height", value.ImageHeight);
        JsonFormat.Write(writer, "background_mean", value.BackgroundMean);
        JsonFormat.Write(writer, "background_sigma", value.BackgroundSigma);
        JsonFormat.Write(writer, "threshold", value.Threshold);
        writer.WriteNumber("num_blobs_raw", value.NumBlobsRaw);
        writer.WriteEndObject();
    }
}
