// Ported to C# from tetra3 0.14.0 (src/centroid_extraction/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>
/// The splitmix64-derived hashes inlined in tetra3's centroid-extraction tests. Both XOR the
/// golden-ratio constant into the input (they do not add it). The <c>render_stars</c> dither uses
/// the full finalizer; the sub-pixel-phase test stops before the last <c>z ^= z &gt;&gt; 31</c>.
/// </summary>
internal static class SplitMix64
{
    private const ulong Golden = 0x9e37_79b9_7f4a_7c15UL;

    /// <summary><c>render_stars</c> noise hash of a pixel index (with the final xor-shift).</summary>
    public static ulong Hash(ulong index)
    {
        ulong z = index ^ Golden;
        z = unchecked((z ^ (z >> 30)) * 0xbf58_476d_1ce4_e5b9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94d0_49bb_1331_11ebUL);
        z ^= z >> 31;
        return z;
    }

    /// <summary>Sub-pixel phase hash of a trial number (no final xor-shift).</summary>
    public static ulong HashNoFinalShift(ulong trial)
    {
        ulong z = trial ^ Golden;
        z = unchecked((z ^ (z >> 30)) * 0xbf58_476d_1ce4_e5b9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94d0_49bb_1331_11ebUL);
        return z;
    }

    /// <summary><c>render_stars</c> dither in [−0.5, 0.5): <c>(z &gt;&gt; 40) as f32 / 16_777_216.0 − 0.5</c>.</summary>
    public static float Dither(ulong index) => ((float)(Hash(index) >> 40) / 16_777_216.0f) - 0.5f;
}
