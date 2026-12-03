// Ported to C# from tetra3 0.14.0 (src/camera_model.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using Tetra3Sharp.Format;

namespace Tetra3Sharp;

// save_to_file / load_from_file: the serde-derived postcard layout of CameraModel, field by field:
//   focal_length_px f64 | image_width u32 | image_height u32 | crpix [f64; 2] | parity_flip bool
//   | distortion: variant u32 (0 None, 1 Radial, 2 Polynomial), then the variant's fields:
//     Radial     k1 k2 k3 p1 p2 f64 | center [f64; 2]
//     Polynomial order u32 | scale f64 | a_coeffs, b_coeffs, ap_coeffs, bp_coeffs: Vec<f64>
// u32 and lengths are varints, f64 eight little-endian bytes, fixed arrays have no length.
// RadialDistortion's #[serde(default)] fields do not make them optional here: postcard decodes
// structs as fixed-length tuples, so a short input is an UnexpectedEnd error.
public readonly partial record struct CameraModel
{
    private const uint VariantNone = 0;
    private const uint VariantRadial = 1;
    private const uint VariantPolynomial = 2;

    /// <summary>
    /// The model's postcard bytes, exactly as tetra3rs serializes a <c>CameraModel</c> (what
    /// <c>save_to_file</c> writes and the Python binding pickles).
    /// </summary>
    public byte[] ToBytes()
    {
        var w = new PostcardWriter(64);
        w.WriteF64(FocalLengthPx);
        w.WriteU32(ImageWidth);
        w.WriteU32(ImageHeight);
        w.WriteF64(CrpixX);
        w.WriteF64(CrpixY);
        w.WriteBool(ParityFlip);
        switch (Distortion)
        {
            case null:
                w.WriteU32(VariantNone);
                break;
            case RadialDistortion r:
                w.WriteU32(VariantRadial);
                w.WriteF64(r.K1);
                w.WriteF64(r.K2);
                w.WriteF64(r.K3);
                w.WriteF64(r.P1);
                w.WriteF64(r.P2);
                w.WriteF64(r.CenterX);
                w.WriteF64(r.CenterY);
                break;
            case PolynomialDistortion p:
                w.WriteU32(VariantPolynomial);
                w.WriteU32(p.Order);
                w.WriteF64(p.Scale);
                WriteVec(w, p.ACoeffs);
                WriteVec(w, p.BCoeffs);
                WriteVec(w, p.ApCoeffs);
                WriteVec(w, p.BpCoeffs);
                break;
            default:
                throw new InvalidOperationException($"unknown distortion type {Distortion.GetType()}");
        }
        return w.ToArray();
    }

    /// <summary>
    /// Decode a camera model from postcard bytes (<see cref="ToBytes"/>, a tetra3rs camera-model file
    /// or the Python binding's pickle bytes) and <see cref="Validate"/> it. Bytes after the model are
    /// ignored, as postcard's <c>from_bytes</c> does.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.Postcard"/> for undecodable bytes, <see cref="Tetra3ErrorKind.InvalidInput"/> for a model that fails validation.</exception>
    public static CameraModel FromBytes(ReadOnlySpan<byte> bytes)
    {
        var r = new PostcardReader(bytes);
        double focal = r.ReadF64();
        uint width = r.ReadU32();
        uint height = r.ReadU32();
        double crpixX = r.ReadF64();
        double crpixY = r.ReadF64();
        bool parity = r.ReadBool();
        Distortion? distortion = r.ReadU32() switch
        {
            VariantNone => null,
            VariantRadial => new RadialDistortion(r.ReadF64(), r.ReadF64(), r.ReadF64(), r.ReadF64(), r.ReadF64(), r.ReadF64(), r.ReadF64()),
            VariantPolynomial => ReadPolynomial(ref r),
            _ => throw Tetra3Exception.Postcard(Postcard.SerdeDeCustom),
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

    /// <summary><c>save_to_file</c>: write <see cref="ToBytes"/> to <paramref name="path"/>.</summary>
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
    /// <c>load_from_file</c>: read and decode a camera-model file (<see cref="FromBytes"/>), which is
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

    private static void WriteVec(PostcardWriter w, ReadOnlySpan<double> values)
    {
        w.WriteUsize(values.Length);
        foreach (double v in values) w.WriteF64(v);
    }

    private static PolynomialDistortion ReadPolynomial(ref PostcardReader r)
    {
        uint order = r.ReadU32();
        double scale = r.ReadF64();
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
            // A length longer than the input can hold: decode element by element until the end,
            // as postcard does, so the error is its UnexpectedEnd.
            while (true) r.ReadF64();
        }
        var v = new double[n];
        for (int i = 0; i < n; i++) v[i] = r.ReadF64();
        return v;
    }
}
