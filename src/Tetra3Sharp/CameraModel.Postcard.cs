using Tetra3Sharp.Format;

namespace Tetra3Sharp;

// The camera-model file: the postcard encoding of the model, field by field (the layout of a
// tetra3rs camera-model file):
//   focal length (double) | image width (uint) | image height (uint) | crpix x, y (double, double)
//   | parity flip (bool) | distortion: variant (uint: 0 none, 1 radial, 2 polynomial), then its fields:
//     radial      k1 k2 k3 p1 p2 (double) | centre x, y (double, double)
//     polynomial  order (uint) | scale (double) | a, b, ap, bp coefficients: double sequences
// uints and sequence lengths are varints, doubles eight little-endian bytes, pairs have no length.
// Every field must be present (p1, p2 and the centre included): fields are read in order, so a
// short input is an unexpected-end error.
public readonly partial record struct CameraModel
{
    private const uint VariantNone = 0;
    private const uint VariantRadial = 1;
    private const uint VariantPolynomial = 2;

    /// <summary>
    /// The model's postcard bytes: the contents of a camera-model file (<see cref="SaveToFile"/>),
    /// byte-identical to what tetra3rs writes and its Python binding pickles.
    /// </summary>
    public byte[] ToBytes()
    {
        var w = new PostcardWriter(64);
        w.WriteDouble(FocalLengthPx);
        w.WriteUInt32(ImageWidth);
        w.WriteUInt32(ImageHeight);
        w.WriteDouble(CrpixX);
        w.WriteDouble(CrpixY);
        w.WriteBool(ParityFlip);
        switch (Distortion)
        {
            case null:
                w.WriteUInt32(VariantNone);
                break;
            case RadialDistortion r:
                w.WriteUInt32(VariantRadial);
                w.WriteDouble(r.K1);
                w.WriteDouble(r.K2);
                w.WriteDouble(r.K3);
                w.WriteDouble(r.P1);
                w.WriteDouble(r.P2);
                w.WriteDouble(r.CenterX);
                w.WriteDouble(r.CenterY);
                break;
            case PolynomialDistortion p:
                w.WriteUInt32(VariantPolynomial);
                w.WriteUInt32(p.Order);
                w.WriteDouble(p.Scale);
                WriteDoubleArray(w, p.ACoeffs);
                WriteDoubleArray(w, p.BCoeffs);
                WriteDoubleArray(w, p.ApCoeffs);
                WriteDoubleArray(w, p.BpCoeffs);
                break;
            default:
                throw new InvalidOperationException($"unknown distortion type {Distortion.GetType()}");
        }
        return w.ToArray();
    }

    /// <summary>
    /// Decode a camera model from postcard bytes (<see cref="ToBytes"/>, a tetra3rs camera-model file
    /// or the Python binding's pickle bytes) and <see cref="Validate"/> it. Bytes after the model are
    /// ignored.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.Postcard"/> for undecodable bytes, <see cref="Tetra3ErrorKind.InvalidInput"/> for a model that fails validation.</exception>
    public static CameraModel FromBytes(ReadOnlySpan<byte> bytes)
    {
        var r = new PostcardReader(bytes);
        double focal = r.ReadDouble();
        uint width = r.ReadUInt32();
        uint height = r.ReadUInt32();
        double crpixX = r.ReadDouble();
        double crpixY = r.ReadDouble();
        bool parity = r.ReadBool();
        Distortion? distortion = r.ReadUInt32() switch
        {
            VariantNone => null,
            VariantRadial => new RadialDistortion(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()),
            VariantPolynomial => ReadPolynomial(ref r),
            _ => throw Tetra3Exception.Postcard(Postcard.CustomError),
        };
        var model = new CameraModel(focal, width, height)
        {
            CrpixX = crpixX,
            CrpixY = crpixY,
            ParityFlip = parity,
            Distortion = distortion,
        };
        model.Validate();
        return model;
    }

    /// <summary>Write <see cref="ToBytes"/> to <paramref name="path"/>.</summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.Io"/> on an I/O error.</exception>
    public void SaveToFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] bytes = ToBytes();
        try
        {
            File.WriteAllBytes(path, bytes);
        }
        catch (Exception e) when (Tetra3Exception.IsFileError(e))
        {
            throw Tetra3Exception.FromFileError(e);
        }
    }

    /// <summary>
    /// Read and decode a camera-model file (<see cref="FromBytes"/>), which is
    /// validated, so a corrupt file fails here rather than on first use.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.Io"/>, <see cref="Tetra3ErrorKind.Postcard"/> or <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public static CameraModel LoadFromFile(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (Tetra3Exception.IsFileError(e))
        {
            throw Tetra3Exception.FromFileError(e);
        }
        return FromBytes(bytes);
    }

    private static void WriteDoubleArray(PostcardWriter w, ReadOnlySpan<double> values)
    {
        w.WriteLength(values.Length);
        foreach (double v in values) w.WriteDouble(v);
    }

    private static PolynomialDistortion ReadPolynomial(ref PostcardReader r)
    {
        uint order = r.ReadUInt32();
        double scale = r.ReadDouble();
        double[] a = ReadVec(ref r);
        double[] b = ReadVec(ref r);
        double[] ap = ReadVec(ref r);
        double[] bp = ReadVec(ref r);
        return new PolynomialDistortion(order, scale, a, b, ap, bp);
    }

    private static double[] ReadVec(ref PostcardReader r)
    {
        int n = r.ReadSeqLength(8);
        if (n < 0)
        {
            // A length longer than the input can hold: read element by element until the input
            // runs out, so the error is an unexpected end (not an allocation of the claimed size).
            while (true) r.ReadDouble();
        }
        var v = new double[n];
        for (int i = 0; i < n; i++) v[i] = r.ReadDouble();
        return v;
    }
}
