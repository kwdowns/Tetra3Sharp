// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>The scene helpers of tetra3's centroid-extraction tests, in f32 as in Rust.</summary>
internal static class StarScenes
{
    /// <summary>
    /// <c>render_stars</c>: Gaussian stars on a background with an optional left-to-right
    /// gradient and deterministic (splitmix64 hash) per-pixel noise of amplitude <paramref name="noise"/>.
    /// </summary>
    public static float[] RenderStars(int width, int height, float bg, float gradient, float noise, float sigmaPx, ReadOnlySpan<(float X, float Y, float Amp)> stars)
    {
        int w = width, h = height;
        var pixels = new float[w * h];
        for (int row = 0; row < h; row++)
        {
            for (int col = 0; col < w; col++)
            {
                float dither = SplitMix64.Dither((ulong)((row * w) + col));
                pixels[(row * w) + col] = bg + (gradient * ((float)col / (float)w)) + (noise * dither);
            }
        }
        foreach ((float sx, float sy, float brightness) in stars)
        {
            AddGaussian(pixels, w, h, sx, sy, brightness, sigmaPx);
        }
        return pixels;
    }

    /// <summary>Adds <c>amp·exp(−r²/(2σ²))</c> to every pixel (Rust: <c>brightness * (-r2 / (2.0 * s * s)).exp()</c>).</summary>
    public static void AddGaussian(float[] pixels, int w, int h, float sx, float sy, float amp, float sigmaPx)
    {
        for (int row = 0; row < h; row++)
        {
            for (int col = 0; col < w; col++)
            {
                float dx = (float)col - sx;
                float dy = (float)row - sy;
                float r2 = (dx * dx) + (dy * dy);
                pixels[(row * w) + col] += amp * MathF.Exp(-r2 / (2.0f * sigmaPx * sigmaPx));
            }
        }
    }

    /// <summary>A flat frame of <paramref name="value"/>.</summary>
    public static float[] Flat(int w, int h, float value)
    {
        var p = new float[w * h];
        Array.Fill(p, value);
        return p;
    }
}
