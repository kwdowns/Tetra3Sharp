using System.Text.Json;

namespace Tetra3Sharp.Serialization;

/// <summary>
/// Reading and writing values the way serde_json does for tetra3's types: non-finite floats as
/// <c>null</c> (and <c>null</c> read back as NaN), fixed-size arrays as JSON arrays, <c>Option</c> as
/// the value or <c>null</c>, unit enum variants as strings and data variants as <c>{"Variant": …}</c>.
/// </summary>
internal static class JsonRust
{
    public static void Write(Utf8JsonWriter w, string name, double v)
    {
        w.WritePropertyName(name);
        Write(w, v);
    }

    public static void Write(Utf8JsonWriter w, string name, float v)
    {
        w.WritePropertyName(name);
        Write(w, v);
    }

    public static void Write(Utf8JsonWriter w, double v)
    {
        if (double.IsFinite(v)) w.WriteNumberValue(v);
        else w.WriteNullValue();
    }

    public static void Write(Utf8JsonWriter w, float v)
    {
        if (float.IsFinite(v)) w.WriteNumberValue(v);
        else w.WriteNullValue();
    }

    public static void WriteArray(Utf8JsonWriter w, string name, ReadOnlySpan<double> values)
    {
        w.WriteStartArray(name);
        foreach (double v in values) Write(w, v);
        w.WriteEndArray();
    }

    public static double ReadDouble(ref Utf8JsonReader r)
    {
        r.Read();
        return r.TokenType == JsonTokenType.Null ? double.NaN : r.GetDouble();
    }

    public static float ReadSingle(ref Utf8JsonReader r)
    {
        r.Read();
        return r.TokenType == JsonTokenType.Null ? float.NaN : r.GetSingle();
    }

    public static double[] ReadDoubleArray(ref Utf8JsonReader r)
    {
        r.Read();
        Expect(ref r, JsonTokenType.StartArray);
        var list = new List<double>();
        while (r.Read() && r.TokenType != JsonTokenType.EndArray)
        {
            list.Add(r.TokenType == JsonTokenType.Null ? double.NaN : r.GetDouble());
        }
        return [.. list];
    }

    /// <summary>Reads the object's properties, calling <paramref name="onProperty"/> with the reader on each name.</summary>
    public static void ReadObject(ref Utf8JsonReader r, PropertyReader onProperty)
    {
        Expect(ref r, JsonTokenType.StartObject);
        while (r.Read() && r.TokenType != JsonTokenType.EndObject)
        {
            Expect(ref r, JsonTokenType.PropertyName);
            string name = r.GetString()!;
            if (!onProperty(name, ref r))
            {
                r.Read();
                r.Skip();
            }
        }
    }

    public delegate bool PropertyReader(string name, ref Utf8JsonReader reader);

    public static void Expect(ref Utf8JsonReader r, JsonTokenType type)
    {
        if (r.TokenType != type) throw new JsonException($"expected {type}, found {r.TokenType}");
    }

    public static JsonException Missing(string type, string field) => new($"{type}: missing field `{field}`");
}
