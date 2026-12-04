using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tetra3Sharp.Serialization;

/// <summary>
/// <see cref="CameraModel"/> in the JSON shape tetra3rs uses: <c>{"focal_length_px", "image_width",
/// "image_height", "crpix", "parity_flip", "distortion"}</c>, the distortion as <c>"None"</c>,
/// <c>{"Radial": {…}}</c> or <c>{"Polynomial": {…}}</c>. Reading validates the model.
/// </summary>
internal sealed class CameraModelJsonConverter : JsonConverter<CameraModel>
{
    public override CameraModel Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => ReadModel(ref reader);

    public override void Write(Utf8JsonWriter writer, CameraModel value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteModel(writer, value);
    }

    internal static void WriteModel(Utf8JsonWriter w, in CameraModel m)
    {
        w.WriteStartObject();
        JsonFormat.Write(w, "focal_length_px", m.FocalLengthPx);
        w.WriteNumber("image_width", m.ImageWidth);
        w.WriteNumber("image_height", m.ImageHeight);
        JsonFormat.WriteArray(w, "crpix", [m.CrpixX, m.CrpixY]);
        w.WriteBoolean("parity_flip", m.ParityFlip);
        w.WritePropertyName("distortion");
        switch (m.Distortion)
        {
            case null:
                w.WriteStringValue("None");
                break;
            case RadialDistortion r:
                w.WriteStartObject();
                w.WriteStartObject("Radial");
                JsonFormat.Write(w, "k1", r.K1);
                JsonFormat.Write(w, "k2", r.K2);
                JsonFormat.Write(w, "k3", r.K3);
                JsonFormat.Write(w, "p1", r.P1);
                JsonFormat.Write(w, "p2", r.P2);
                JsonFormat.WriteArray(w, "center", [r.CenterX, r.CenterY]);
                w.WriteEndObject();
                w.WriteEndObject();
                break;
            case PolynomialDistortion p:
                w.WriteStartObject();
                w.WriteStartObject("Polynomial");
                w.WriteNumber("order", p.Order);
                JsonFormat.Write(w, "scale", p.Scale);
                JsonFormat.WriteArray(w, "a_coeffs", p.ACoeffs);
                JsonFormat.WriteArray(w, "b_coeffs", p.BCoeffs);
                JsonFormat.WriteArray(w, "ap_coeffs", p.ApCoeffs);
                JsonFormat.WriteArray(w, "bp_coeffs", p.BpCoeffs);
                w.WriteEndObject();
                w.WriteEndObject();
                break;
            default:
                throw new JsonException($"unknown distortion type {m.Distortion.GetType().Name}");
        }
        w.WriteEndObject();
    }

    internal static CameraModel ReadModel(ref Utf8JsonReader reader)
    {
        double f = double.NaN;
        uint width = 0, height = 0;
        double[]? crpix = null;
        bool parity = false;
        Distortion? distortion = null;
        bool hasF = false, hasW = false, hasH = false, hasCrpix = false, hasParity = false;
        JsonFormat.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "focal_length_px": f = JsonFormat.ReadDouble(ref r); hasF = true; return true;
                case "image_width": r.Read(); width = r.GetUInt32(); hasW = true; return true;
                case "image_height": r.Read(); height = r.GetUInt32(); hasH = true; return true;
                case "crpix": crpix = JsonFormat.ReadDoubleArray(ref r); hasCrpix = true; return true;
                case "parity_flip": r.Read(); parity = r.GetBoolean(); hasParity = true; return true;
                case "distortion": r.Read(); distortion = ReadDistortion(ref r); return true;
                default: return false;
            }
        });
        if (!hasF) throw JsonFormat.Missing("CameraModel", "focal_length_px");
        if (!hasW) throw JsonFormat.Missing("CameraModel", "image_width");
        if (!hasH) throw JsonFormat.Missing("CameraModel", "image_height");
        if (!hasCrpix || crpix!.Length != 2) throw JsonFormat.Missing("CameraModel", "crpix");
        if (!hasParity) throw JsonFormat.Missing("CameraModel", "parity_flip");
        var model = new CameraModel(f, width, height)
        {
            CrpixX = crpix[0],
            CrpixY = crpix[1],
            ParityFlip = parity,
            Distortion = distortion,
        };
        if (!model.TryValidate(out string? error)) throw new JsonException(error);
        return model;
    }

    // A tagged value: "None", or {"Radial": {...}} / {"Polynomial": {...}}.
    private static Distortion? ReadDistortion(ref Utf8JsonReader r)
    {
        if (r.TokenType == JsonTokenType.String)
        {
            string? v = r.GetString();
            return v == "None" ? null : throw new JsonException($"unknown distortion variant `{v}`");
        }
        JsonFormat.Expect(ref r, JsonTokenType.StartObject);
        r.Read();
        JsonFormat.Expect(ref r, JsonTokenType.PropertyName);
        string variant = r.GetString()!;
        r.Read();
        Distortion? d = variant switch
        {
            "None" => SkipUnit(ref r),
            "Radial" => ReadRadial(ref r),
            "Polynomial" => ReadPolynomial(ref r),
            _ => throw new JsonException($"unknown distortion variant `{variant}`"),
        };
        r.Read();
        JsonFormat.Expect(ref r, JsonTokenType.EndObject);
        return d;
    }

    private static Distortion? SkipUnit(ref Utf8JsonReader r)
    {
        r.Skip();
        return null;
    }

    private static RadialDistortion ReadRadial(ref Utf8JsonReader reader)
    {
        double k1 = double.NaN, k2 = double.NaN, k3 = double.NaN, p1 = 0, p2 = 0;
        double[] center = [0.0, 0.0];
        bool h1 = false, h2 = false, h3 = false;
        JsonFormat.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "k1": k1 = JsonFormat.ReadDouble(ref r); h1 = true; return true;
                case "k2": k2 = JsonFormat.ReadDouble(ref r); h2 = true; return true;
                case "k3": k3 = JsonFormat.ReadDouble(ref r); h3 = true; return true;
                // p1, p2 and center are optional (zero when absent).
                case "p1": p1 = JsonFormat.ReadDouble(ref r); return true;
                case "p2": p2 = JsonFormat.ReadDouble(ref r); return true;
                case "center": center = JsonFormat.ReadDoubleArray(ref r); return true;
                default: return false;
            }
        });
        if (!h1) throw JsonFormat.Missing("RadialDistortion", "k1");
        if (!h2) throw JsonFormat.Missing("RadialDistortion", "k2");
        if (!h3) throw JsonFormat.Missing("RadialDistortion", "k3");
        if (center.Length != 2) throw new JsonException("RadialDistortion: center must have 2 elements");
        return new RadialDistortion(k1, k2, k3, p1, p2, center[0], center[1]);
    }

    private static PolynomialDistortion ReadPolynomial(ref Utf8JsonReader reader)
    {
        uint order = 0;
        double scale = double.NaN;
        double[]? a = null, b = null, ap = null, bp = null;
        bool hasOrder = false, hasScale = false;
        JsonFormat.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "order": r.Read(); order = r.GetUInt32(); hasOrder = true; return true;
                case "scale": scale = JsonFormat.ReadDouble(ref r); hasScale = true; return true;
                case "a_coeffs": a = JsonFormat.ReadDoubleArray(ref r); return true;
                case "b_coeffs": b = JsonFormat.ReadDoubleArray(ref r); return true;
                case "ap_coeffs": ap = JsonFormat.ReadDoubleArray(ref r); return true;
                case "bp_coeffs": bp = JsonFormat.ReadDoubleArray(ref r); return true;
                default: return false;
            }
        });
        if (!hasOrder) throw JsonFormat.Missing("PolynomialDistortion", "order");
        if (!hasScale) throw JsonFormat.Missing("PolynomialDistortion", "scale");
        return new PolynomialDistortion(
            order, scale,
            a ?? throw JsonFormat.Missing("PolynomialDistortion", "a_coeffs"),
            b ?? throw JsonFormat.Missing("PolynomialDistortion", "b_coeffs"),
            ap ?? throw JsonFormat.Missing("PolynomialDistortion", "ap_coeffs"),
            bp ?? throw JsonFormat.Missing("PolynomialDistortion", "bp_coeffs"));
    }
}
