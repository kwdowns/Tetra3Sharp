using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Tetra3Sharp.LinearAlgebra;

namespace Tetra3Sharp.Serialization;

/// <summary>
/// <see cref="SolveResult"/> as serde writes tetra3's <c>SolveResult = Result&lt;Solution, SolveFailure&gt;</c>:
/// <c>{"Ok": {solution}}</c> with the <c>Solution</c> fields in declaration order, or
/// <c>{"Err": {"status": "NoMatch", "solve_time_ms": …}}</c>. A deserialized solution is a new
/// object, not tied to any solver.
/// </summary>
internal sealed class SolveResultJsonConverter : JsonConverter<SolveResult>
{
    public override SolveResult Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        JsonRust.Expect(ref reader, JsonTokenType.StartObject);
        reader.Read();
        JsonRust.Expect(ref reader, JsonTokenType.PropertyName);
        string tag = reader.GetString()!;
        reader.Read();
        SolveResult result;
        if (tag == "Ok")
        {
            Solution s = ReadSolution(ref reader);
            result = new SolveResult(s, SolveStatus.MatchFound, s.SolveTimeMs);
        }
        else if (tag == "Err")
        {
            SolveStatus status = SolveStatus.NoMatch;
            float ms = float.NaN;
            bool hasStatus = false, hasMs = false;
            JsonRust.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
            {
                switch (name)
                {
                    case "status": r.Read(); status = ParseStatus(r.GetString()); hasStatus = true; return true;
                    case "solve_time_ms": ms = JsonRust.ReadSingle(ref r); hasMs = true; return true;
                    default: return false;
                }
            });
            if (!hasStatus) throw JsonRust.Missing("SolveFailure", "status");
            if (!hasMs) throw JsonRust.Missing("SolveFailure", "solve_time_ms");
            result = new SolveResult(null, status, ms);
        }
        else
        {
            throw new JsonException($"unknown variant `{tag}`, expected `Ok` or `Err`");
        }
        reader.Read();
        JsonRust.Expect(ref reader, JsonTokenType.EndObject);
        return result;
    }

    public override void Write(Utf8JsonWriter writer, SolveResult value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        if (value.Solution is Solution s)
        {
            writer.WritePropertyName("Ok");
            WriteSolution(writer, s);
        }
        else
        {
            writer.WriteStartObject("Err");
            writer.WriteString("status", value.Status switch
            {
                SolveStatus.NoMatch => "NoMatch",
                SolveStatus.Timeout => "Timeout",
                SolveStatus.TooFew => "TooFew",
                SolveStatus.InvalidConfig => "InvalidConfig",
                _ => throw new JsonException($"{value.Status} is not a failure status"),
            });
            JsonRust.Write(writer, "solve_time_ms", value.SolveTimeMs);
            writer.WriteEndObject();
        }
        writer.WriteEndObject();
    }

    private static SolveStatus ParseStatus(string? s) => s switch
    {
        "NoMatch" => SolveStatus.NoMatch,
        "Timeout" => SolveStatus.Timeout,
        "TooFew" => SolveStatus.TooFew,
        "InvalidConfig" => SolveStatus.InvalidConfig,
        _ => throw new JsonException($"unknown SolveStatus `{s}`"),
    };

    private static void WriteSolution(Utf8JsonWriter w, Solution s)
    {
        w.WriteStartObject();
        w.WriteStartObject("qicrs2cam");
        JsonRust.Write(w, "w", s.Quaternion.W);
        JsonRust.Write(w, "x", s.Quaternion.X);
        JsonRust.Write(w, "y", s.Quaternion.Y);
        JsonRust.Write(w, "z", s.Quaternion.Z);
        w.WriteEndObject();
        JsonRust.Write(w, "fov_rad", s.FovRad);
        w.WriteNumber("num_matches", s.NumMatches);
        JsonRust.Write(w, "rmse_rad", s.RmseRad);
        JsonRust.Write(w, "p90e_rad", s.P90eRad);
        JsonRust.Write(w, "max_err_rad", s.MaxErrRad);
        JsonRust.Write(w, "prob", s.Prob);
        JsonRust.Write(w, "solve_time_ms", s.SolveTimeMs);
        w.WriteStartArray("attitude_cov_rad2");
        for (int i = 0; i < 3; i++)
        {
            w.WriteStartArray();
            for (int j = 0; j < 3; j++) JsonRust.Write(w, s.AttitudeCovariance(i, j));
            w.WriteEndArray();
        }
        w.WriteEndArray();
        w.WriteBoolean("parity_flip", s.ParityFlip);
        w.WritePropertyName("observer_velocity_km_s");
        if (s.ObserverVelocityKmS is Vector3D v)
        {
            w.WriteStartArray();
            JsonRust.Write(w, v.X);
            JsonRust.Write(w, v.Y);
            JsonRust.Write(w, v.Z);
            w.WriteEndArray();
        }
        else
        {
            w.WriteNullValue();
        }
        w.WriteStartArray("matched_catalog_ids");
        foreach (long id in s.MatchedCatalogIds) w.WriteNumberValue(id);
        w.WriteEndArray();
        w.WriteStartArray("matched_centroid_indices");
        foreach (int i in s.MatchedCentroidIndices) w.WriteNumberValue(i);
        w.WriteEndArray();
        Matrix2D cd = s.CdMatrix;
        w.WriteStartArray("cd_matrix");
        w.WriteStartArray();
        JsonRust.Write(w, cd.A00);
        JsonRust.Write(w, cd.A01);
        w.WriteEndArray();
        w.WriteStartArray();
        JsonRust.Write(w, cd.A10);
        JsonRust.Write(w, cd.A11);
        w.WriteEndArray();
        w.WriteEndArray();
        JsonRust.WriteArray(w, "crval_rad", [s.CrvalRaRad, s.CrvalDecRad]);
        w.WritePropertyName("camera_model");
        CameraModelJsonConverter.WriteModel(w, s.CameraModel);
        JsonRust.Write(w, "theta_rad", s.ThetaRad);
        w.WriteEndObject();
    }

    private static Solution ReadSolution(ref Utf8JsonReader reader)
    {
        var s = new Solution();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long[] ids = [];
        int[] idx = [];
        JsonRust.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            seen.Add(name);
            switch (name)
            {
                case "qicrs2cam":
                    float qw = 0, qx = 0, qy = 0, qz = 0;
                    r.Read();
                    JsonRust.ReadObject(ref r, (string n, ref Utf8JsonReader q) =>
                    {
                        switch (n)
                        {
                            case "w": qw = JsonRust.ReadSingle(ref q); return true;
                            case "x": qx = JsonRust.ReadSingle(ref q); return true;
                            case "y": qy = JsonRust.ReadSingle(ref q); return true;
                            case "z": qz = JsonRust.ReadSingle(ref q); return true;
                            default: return false;
                        }
                    });
                    s.Quaternion = new Quaternion(qx, qy, qz, qw);
                    return true;
                case "fov_rad": s.FovRad = JsonRust.ReadSingle(ref r); return true;
                case "num_matches": r.Read(); s.NumMatches = r.GetUInt32(); return true;
                case "rmse_rad": s.RmseRad = JsonRust.ReadSingle(ref r); return true;
                case "p90e_rad": s.P90eRad = JsonRust.ReadSingle(ref r); return true;
                case "max_err_rad": s.MaxErrRad = JsonRust.ReadSingle(ref r); return true;
                case "prob": s.Prob = JsonRust.ReadDouble(ref r); return true;
                case "solve_time_ms": s.SolveTimeMs = JsonRust.ReadSingle(ref r); return true;
                case "attitude_cov_rad2":
                    double[] c = ReadMatrix(ref r, 3);
                    s.AttitudeCov = new Double3x3(c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]);
                    return true;
                case "parity_flip": r.Read(); s.ParityFlip = r.GetBoolean(); return true;
                case "observer_velocity_km_s":
                    r.Read();
                    if (r.TokenType == JsonTokenType.Null)
                    {
                        s.ObserverVelocityKmS = null;
                        return true;
                    }
                    double vx = JsonRust.ReadDouble(ref r), vy = JsonRust.ReadDouble(ref r), vz = JsonRust.ReadDouble(ref r);
                    r.Read();
                    JsonRust.Expect(ref r, JsonTokenType.EndArray);
                    s.ObserverVelocityKmS = new Vector3D(vx, vy, vz);
                    return true;
                case "matched_catalog_ids":
                    r.Read();
                    var idList = new List<long>();
                    while (r.Read() && r.TokenType != JsonTokenType.EndArray) idList.Add(r.GetInt64());
                    ids = [.. idList];
                    return true;
                case "matched_centroid_indices":
                    r.Read();
                    var ixList = new List<int>();
                    while (r.Read() && r.TokenType != JsonTokenType.EndArray) ixList.Add(r.GetInt32());
                    idx = [.. ixList];
                    return true;
                case "cd_matrix":
                    double[] cd = ReadMatrix(ref r, 2);
                    s.CdMatrix = new Matrix2D(cd[0], cd[1], cd[2], cd[3]);
                    return true;
                case "crval_rad":
                    double[] crval = JsonRust.ReadDoubleArray(ref r);
                    if (crval.Length != 2) throw new JsonException("Solution: crval_rad must have 2 elements");
                    s.CrvalRaRad = crval[0];
                    s.CrvalDecRad = crval[1];
                    return true;
                case "camera_model": r.Read(); s.CameraModel = CameraModelJsonConverter.ReadModel(ref r); return true;
                case "theta_rad": s.ThetaRad = JsonRust.ReadDouble(ref r); return true;
                default:
                    seen.Remove(name);
                    return false;
            }
        });
        foreach (string field in RequiredFields)
        {
            if (!seen.Contains(field)) throw JsonRust.Missing("Solution", field);
        }
        if (ids.Length != idx.Length) throw new JsonException("Solution: matched_catalog_ids and matched_centroid_indices differ in length");
        s.ResetMatches(ids.Length, out Span<long> idSpan, out Span<int> idxSpan);
        ids.CopyTo(idSpan);
        idx.CopyTo(idxSpan);
        return s;
    }

    private static readonly string[] RequiredFields =
    [
        "qicrs2cam", "fov_rad", "num_matches", "rmse_rad", "p90e_rad", "max_err_rad", "prob", "solve_time_ms",
        "attitude_cov_rad2", "parity_flip", "matched_catalog_ids", "matched_centroid_indices", "cd_matrix",
        "crval_rad", "camera_model", "theta_rad",
    ];

    private static double[] ReadMatrix(ref Utf8JsonReader r, int n)
    {
        var m = new double[n * n];
        r.Read();
        JsonRust.Expect(ref r, JsonTokenType.StartArray);
        for (int i = 0; i < n; i++)
        {
            r.Read();
            JsonRust.Expect(ref r, JsonTokenType.StartArray);
            for (int j = 0; j < n; j++) m[(i * n) + j] = JsonRust.ReadDouble(ref r);
            r.Read();
            JsonRust.Expect(ref r, JsonTokenType.EndArray);
        }
        r.Read();
        JsonRust.Expect(ref r, JsonTokenType.EndArray);
        return m;
    }
}
