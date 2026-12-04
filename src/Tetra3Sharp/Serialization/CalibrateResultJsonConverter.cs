using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tetra3Sharp.Serialization;

/// <summary><see cref="CalibrateResult"/> in the JSON shape tetra3rs uses.</summary>
internal sealed class CalibrateResultJsonConverter : JsonConverter<CalibrateResult>
{
    public override CalibrateResult Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        CameraModel? model = null;
        double before = double.NaN, after = double.NaN;
        int inliers = -1, outliers = -1;
        uint iterations = 0;
        bool hasIter = false;
        JsonFormat.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "camera_model": r.Read(); model = CameraModelJsonConverter.ReadModel(ref r); return true;
                case "rmse_before_px": before = JsonFormat.ReadDouble(ref r); return true;
                case "rmse_after_px": after = JsonFormat.ReadDouble(ref r); return true;
                case "n_inliers": r.Read(); inliers = r.GetInt32(); return true;
                case "n_outliers": r.Read(); outliers = r.GetInt32(); return true;
                case "iterations": r.Read(); iterations = r.GetUInt32(); hasIter = true; return true;
                default: return false;
            }
        });
        if (model is null) throw JsonFormat.Missing("CalibrateResult", "camera_model");
        if (inliers < 0) throw JsonFormat.Missing("CalibrateResult", "n_inliers");
        if (outliers < 0) throw JsonFormat.Missing("CalibrateResult", "n_outliers");
        if (!hasIter) throw JsonFormat.Missing("CalibrateResult", "iterations");
        return new CalibrateResult(model.Value, before, after, inliers, outliers, iterations);
    }

    public override void Write(Utf8JsonWriter writer, CalibrateResult value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStartObject();
        writer.WritePropertyName("camera_model");
        CameraModelJsonConverter.WriteModel(writer, value.CameraModel);
        JsonFormat.Write(writer, "rmse_before_px", value.RmseBeforePx);
        JsonFormat.Write(writer, "rmse_after_px", value.RmseAfterPx);
        writer.WriteNumber("n_inliers", value.NInliers);
        writer.WriteNumber("n_outliers", value.NOutliers);
        writer.WriteNumber("iterations", value.Iterations);
        writer.WriteEndObject();
    }
}
