using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tetra3Sharp.Serialization;

/// <summary><see cref="Centroid"/> as tetra3's serde derive writes it: <c>{"x", "y", "mass", "cov"}</c>, <c>cov</c> as rows.</summary>
internal sealed class CentroidJsonConverter : JsonConverter<Centroid>
{
    public override Centroid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        float x = float.NaN, y = float.NaN;
        float? mass = null;
        Matrix2F? cov = null;
        bool hasX = false, hasY = false;
        JsonRust.ReadObject(ref reader, (string name, ref Utf8JsonReader r) =>
        {
            switch (name)
            {
                case "x": x = JsonRust.ReadSingle(ref r); hasX = true; return true;
                case "y": y = JsonRust.ReadSingle(ref r); hasY = true; return true;
                case "mass":
                    r.Read();
                    mass = r.TokenType == JsonTokenType.Null ? null : r.GetSingle();
                    return true;
                case "cov":
                    r.Read();
                    if (r.TokenType == JsonTokenType.Null)
                    {
                        cov = null;
                        return true;
                    }
                    Span<float> m = stackalloc float[4];
                    for (int row = 0; row < 2; row++)
                    {
                        r.Read();
                        JsonRust.Expect(ref r, JsonTokenType.StartArray);
                        for (int col = 0; col < 2; col++) m[(row * 2) + col] = JsonRust.ReadSingle(ref r);
                        r.Read();
                        JsonRust.Expect(ref r, JsonTokenType.EndArray);
                    }
                    r.Read();
                    JsonRust.Expect(ref r, JsonTokenType.EndArray);
                    cov = new Matrix2F(m[0], m[1], m[2], m[3]);
                    return true;
                default:
                    return false;
            }
        });
        if (!hasX) throw JsonRust.Missing("Centroid", "x");
        if (!hasY) throw JsonRust.Missing("Centroid", "y");
        return new Centroid(x, y, mass, cov);
    }

    public override void Write(Utf8JsonWriter writer, Centroid value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        JsonRust.Write(writer, "x", value.X);
        JsonRust.Write(writer, "y", value.Y);
        writer.WritePropertyName("mass");
        if (value.Mass is float m) JsonRust.Write(writer, m);
        else writer.WriteNullValue();
        writer.WritePropertyName("cov");
        if (value.Cov is Matrix2F c)
        {
            writer.WriteStartArray();
            writer.WriteStartArray();
            JsonRust.Write(writer, c.M00);
            JsonRust.Write(writer, c.M01);
            writer.WriteEndArray();
            writer.WriteStartArray();
            JsonRust.Write(writer, c.M10);
            JsonRust.Write(writer, c.M11);
            writer.WriteEndArray();
            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNullValue();
        }
        writer.WriteEndObject();
    }
}
