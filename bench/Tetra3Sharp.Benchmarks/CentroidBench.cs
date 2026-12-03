using BenchmarkDotNet.Attributes;
using Tetra3Sharp;
using Tetra3Sharp.CentroidExtraction;

namespace Tetra3Sharp.Benchmarks;

/// <summary>
/// Centroid extraction (category PlateSolve): the default CCL path and the fast path on
/// u8 luma at 1280×800 and 1280×720, through one warmed <see cref="CentroidExtractor"/> writing
/// into a caller span (0 B allocated per frame). The baseline engine spent 241.6 ms per
/// 1280×720 frame here at 1200 MHz. The synthetic frame is generated in setup (no data files
/// needed on the Pi): sky 30 DN with read and shot noise, 400 Gaussian stars (σ 1.5 px) with a
/// magnitude-like flux spread, a few saturated, quantised to u8. <see cref="Simd"/> = false is the
/// scalar port (before), true the <c>Vector128</c> passes (after); both give
/// bit-identical output.
/// </summary>
[MemoryDiagnoser]
[BenchmarkCategory("PlateSolve")]
public class CentroidBench
{
    private const int Width = 1280;

    private byte[] _luma = null!;
    private CentroidExtractor _extractor = null!;
    private Centroid[] _output = null!;
    private readonly CentroidExtractionConfig _ccl = new();
    private readonly FastCentroidConfig _fast = new();

    [Params(800, 720)]
    public int Height { get; set; }

    [Params(false, true)]
    public bool Simd { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _luma = Render(Width, Height, starCount: 400, seed: 0x5EED_0001UL + (ulong)Height);
        _extractor = new CentroidExtractor(Width, 800, Simd);
        if (_extractor.UseSimd != Simd) throw new InvalidOperationException("Vector128 is not hardware-accelerated here");
        _output = new Centroid[256];
        // Warm the grow-only buffers, and refuse to time the validation-failure path.
        if (_extractor.Extract(_luma, Width, Height, Width, _ccl, _output, out CentroidExtractionStats c) != CentroidExtractionStatus.Ok || c.Count == 0)
        {
            throw new InvalidOperationException($"CCL extraction failed in setup: {_extractor.LastError}");
        }
        if (_extractor.ExtractFast(_luma, Width, Height, Width, _fast, _output, out CentroidExtractionStats f) != CentroidExtractionStatus.Ok || f.Count == 0)
        {
            throw new InvalidOperationException($"fast extraction failed in setup: {_extractor.LastError}");
        }
    }

    /// <summary>Default CCL path: local background (64), matched filter σ 1.5, annulus moments.</summary>
    [Benchmark(Baseline = true)]
    public int Ccl()
    {
        _extractor.Extract(_luma, Width, Height, Width, _ccl, _output, out CentroidExtractionStats stats);
        return stats.Count;
    }

    /// <summary>Fast single-pass path: coarse grid (64), packed mask, run moments.</summary>
    [Benchmark]
    public int Fast()
    {
        _extractor.ExtractFast(_luma, Width, Height, Width, _fast, _output, out CentroidExtractionStats stats);
        return stats.Count;
    }

    private static byte[] Render(int w, int h, int starCount, ulong seed)
    {
        ulong s = seed | 1;
        double Next()
        {
            s ^= s << 13;
            s ^= s >> 7;
            s ^= s << 17;
            return (s >> 11) * (1.0 / (1UL << 53));
        }
        double Gauss() => Math.Sqrt(-2.0 * Math.Log(Math.Max(Next(), 1e-12))) * Math.Cos(2.0 * Math.PI * Next());

        var signal = new double[w * h];
        const double sigma = 1.5;
        for (int k = 0; k < starCount; k++)
        {
            double x = Next() * (w - 1);
            double y = Next() * (h - 1);
            double flux = 40000.0 * Math.Pow(10.0, -0.4 * 5.0 * Next());
            double amp = flux / (2.0 * Math.PI * sigma * sigma);
            int x0 = Math.Max((int)(x - 8), 0), x1 = Math.Min((int)(x + 8), w - 1);
            int y0 = Math.Max((int)(y - 8), 0), y1 = Math.Min((int)(y + 8), h - 1);
            for (int r = y0; r <= y1; r++)
            {
                for (int c = x0; c <= x1; c++)
                {
                    double dx = c - x, dy = r - y;
                    signal[(r * w) + c] += amp * Math.Exp(-((dx * dx) + (dy * dy)) / (2.0 * sigma * sigma));
                }
            }
        }
        var luma = new byte[w * h];
        for (int i = 0; i < luma.Length; i++)
        {
            double lam = 30.0 + signal[i];
            double dn = lam + (Math.Sqrt(lam) * Gauss()) + (3.0 * Gauss());
            luma[i] = (byte)Math.Clamp(Math.Round(dn), 0.0, 255.0);
        }
        return luma;
    }
}
