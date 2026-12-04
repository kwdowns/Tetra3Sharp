using System.Numerics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;
using Tetra3Sharp.Tests.Fixtures;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Shared plumbing of the solve oracle gates: golden centroids → <see cref="Centroid"/>s,
/// the Python binding's config conversions, and the per-solve comparison with its tolerances.
/// </summary>
internal static class SolveGolden
{
    public const double RaDecTolArcsec = 1.0;
    public const double RollTolDeg = 0.01;
    public const double FovTolRel = 1e-6;
    public const double ProbTolFactor = 2.0;

    /// <summary>
    /// Golden centroid rows <c>[x, y, brightness, cxx, cxy, cyy]</c> (float big-endian hex, nulls for
    /// absent values). Arm A keeps the covariance (the extractor's Centroid objects); arm B is the
    /// binding's Nx3 float32 array, which keeps only <c>mass = brightness</c>.
    /// </summary>
    public static Centroid[] Centroids(JsonElement rows, bool withCov)
    {
        var list = new Centroid[rows.GetArrayLength()];
        int i = 0;
        foreach (JsonElement r in rows.EnumerateArray())
        {
            float x = OracleData.F32(r[0].GetString()!);
            float y = OracleData.F32(r[1].GetString()!);
            float? b = r[2].ValueKind == JsonValueKind.Null ? null : OracleData.F32(r[2].GetString()!);
            Matrix2F? cov = null;
            if (withCov && r[3].ValueKind != JsonValueKind.Null)
            {
                float cxx = OracleData.F32(r[3].GetString()!);
                float cxy = OracleData.F32(r[4].GetString()!);
                float cyy = OracleData.F32(r[5].GetString()!);
                cov = new Matrix2F(cxx, cxy, cxy, cyy);
            }
            // The Nx3 array arm has a NaN-free float32 brightness column; a missing brightness never occurs there.
            list[i++] = new Centroid(x, y, b, cov);
        }
        return list;
    }

    /// <summary>
    /// The binding's <c>solve_from_centroids(fov_estimate_deg=, fov_max_error_deg=, …)</c>: degrees
    /// cast to float and converted with <see cref="FloatMath.ToRadians(float)"/>, then <see cref="SolveConfig.Create(float, uint, uint)"/>.
    /// </summary>
    public static SolveConfig OracleConfig(JsonElement kwargs, uint width, uint height, ulong? maxPatternsOverride = null, double? fovMaxErrorDegOverride = null)
    {
        float fovDeg = (float)kwargs.GetProperty("fov_estimate_deg").GetDouble();
        SolveConfig c = SolveConfig.Create(FloatMath.ToRadians(fovDeg), width, height);
        c.FovMaxErrorRad = FloatMath.ToRadians((float)(fovMaxErrorDegOverride ?? kwargs.GetProperty("fov_max_error_deg").GetDouble()));
        c.MatchRadius = (float)kwargs.GetProperty("match_radius").GetDouble();
        c.MatchThreshold = kwargs.GetProperty("match_threshold").GetDouble();
        c.SolveTimeoutMs = kwargs.GetProperty("solve_timeout_ms").ValueKind == JsonValueKind.Null ? null : kwargs.GetProperty("solve_timeout_ms").GetUInt64();
        c.MaxPatternsChecked = maxPatternsOverride ?? kwargs.GetProperty("max_patterns_checked").GetUInt64();
        c.PatternCheckingStars = kwargs.GetProperty("pattern_checking_stars").GetUInt32();
        return c;
    }

    /// <summary>
    /// The binding's tracking kwargs: <c>attitude_hint=[w, x, y, z]</c> (Python floats cast to float),
    /// <c>hint_uncertainty_deg</c> (cast to float, then converted to radians) and <c>strict_hint</c>.
    /// </summary>
    public static void ApplyHint(SolveConfig c, JsonElement hintWxyz, JsonElement trackKwargs, double? hintUncertaintyDegOverride = null)
    {
        c.AttitudeHint = QuaternionMath.Create(
            (float)hintWxyz[0].GetDouble(), (float)hintWxyz[1].GetDouble(), (float)hintWxyz[2].GetDouble(), (float)hintWxyz[3].GetDouble());
        c.HintUncertaintyRad = FloatMath.ToRadians((float)(hintUncertaintyDegOverride ?? trackKwargs.GetProperty("hint_uncertainty_deg").GetDouble()));
        c.StrictHint = trackKwargs.GetProperty("strict_hint").GetBoolean();
    }

    /// <summary>The binding's status string.</summary>
    public static string StatusName(in SolveResult r) => r.IsSuccess
        ? "match_found"
        : r.Status switch
        {
            SolveStatus.NoMatch => "no_match",
            SolveStatus.Timeout => "timeout",
            SolveStatus.TooFew => "too_few",
            _ => "invalid_config",
        };

    /// <summary>Running maxima of the tolerance quantities over a gate run.</summary>
    internal sealed class Summary
    {
        public int Cases;
        public int Solved;
        public double MaxRaDecArcsec;
        public double MaxRollDeg;
        public double MaxFovRel;
        public double MaxProbFactor = 1.0;
        /// <summary>Solved cases whose probability is not bit-equal to the oracle's.</summary>
        public int ProbNotBitEqual;
        /// <summary>Solved cases whose ordered (centroid index, catalog id) pairs differ from the oracle's.</summary>
        public int PairingDiffers;
        public readonly List<string> Failures = [];
        public readonly StringBuilder Table = new();

        public string Render() =>
            string.Create(CultureInfo.InvariantCulture, $"cases={Cases} solved={Solved} maxRaDec={MaxRaDecArcsec:G17}\" maxRoll={MaxRollDeg:G17}° maxFovRel={MaxFovRel:G17} maxProbFactor={MaxProbFactor:G17} probNotBitEqual={ProbNotBitEqual}/{Solved} pairingDiffers={PairingDiffers}/{Solved}\n") + Table;
    }

    /// <summary>
    /// Compares one solve with its golden arm: the status exactly; on success the
    /// matched catalog-id set, the ordered (centroid index, catalog id) pairs and parity exactly, RA/Dec (binding derivation) within 1″, roll within
    /// 0.01°, FOV within 1e-6 relative, probability within a factor of 2. Violations are added to
    /// <see cref="Summary.Failures"/>.
    /// </summary>
    public static void Compare(string label, in SolveResult r, JsonElement golden, Summary sum, ulong patternsChecked)
    {
        sum.Cases++;
        string want = golden.GetProperty("status").GetString()!;
        string got = StatusName(r);
        if (want != got)
        {
            sum.Failures.Add($"{label}: status {got}, oracle {want}");
            sum.Table.Append(CultureInfo.InvariantCulture, $"{label} status {got} != {want}\n");
            return;
        }
        if (!r.IsSuccess)
        {
            sum.Table.Append(CultureInfo.InvariantCulture, $"{label} {got} (patterns {patternsChecked}, {r.SolveTimeMs:F1} ms)\n");
            return;
        }
        sum.Solved++;
        Solution s = r.Solution!;
        long[] wantIds = [.. golden.GetProperty("matched_catalog_ids").EnumerateArray().Select(e => e.GetInt64())];
        long[] gotIds = s.MatchedCatalogIds.ToArray();
        Array.Sort(wantIds);
        Array.Sort(gotIds);
        if (!wantIds.AsSpan().SequenceEqual(gotIds))
        {
            sum.Failures.Add($"{label}: matched id set differs ({gotIds.Length} vs oracle {wantIds.Length}; {gotIds.Except(wantIds).Count()} extra, {wantIds.Except(gotIds).Count()} missing)");
        }
        // Exact (centroid index, catalog id) pairs in the oracle's order: covers the original-index
        // remap and the finalize match order, which the id-set check above cannot see.
        long[] wantOrdered = [.. golden.GetProperty("matched_catalog_ids").EnumerateArray().Select(e => e.GetInt64())];
        int[] wantIdx = [.. golden.GetProperty("matched_centroids").EnumerateArray().Select(e => e.GetInt32())];
        if (!wantOrdered.AsSpan().SequenceEqual(s.MatchedCatalogIds) || !wantIdx.AsSpan().SequenceEqual(s.MatchedCentroidIndices))
        {
            sum.PairingDiffers++;
            sum.Failures.Add($"{label}: ordered (centroid, catalog id) pairs differ from the oracle's");
        }
        bool wantParity = golden.GetProperty("parity_flip").GetBoolean();
        if (wantParity != s.ParityFlip) sum.Failures.Add($"{label}: parity {s.ParityFlip}, oracle {wantParity}");

        (double ra, double dec, double roll) = s.RaDecRoll();
        double gRa = golden.GetProperty("ra_deg").GetDouble();
        double gDec = golden.GetProperty("dec_deg").GetDouble();
        double gRoll = golden.GetProperty("roll_deg").GetDouble();
        double dRa = WrapDeg(ra - gRa) * Math.Cos(gDec * Math.PI / 180.0) * 3600.0;
        double dDec = (dec - gDec) * 3600.0;
        double raDec = Math.Max(Math.Abs(dRa), Math.Abs(dDec));
        double dRoll = Math.Abs(WrapDeg(roll - gRoll));
        double gFov = golden.GetProperty("fov_deg").GetDouble();
        double fovRel = Math.Abs(s.FovDeg - gFov) / gFov;
        double gProb = golden.GetProperty("probability").GetDouble();
        double probFactor = s.Prob == gProb ? 1.0 : Math.Max(s.Prob / gProb, gProb / s.Prob);
        if (double.IsNaN(probFactor)) probFactor = double.PositiveInfinity;
        if (BitConverter.DoubleToInt64Bits(s.Prob) != BitConverter.DoubleToInt64Bits(gProb)) sum.ProbNotBitEqual++;

        sum.MaxRaDecArcsec = Math.Max(sum.MaxRaDecArcsec, raDec);
        sum.MaxRollDeg = Math.Max(sum.MaxRollDeg, dRoll);
        sum.MaxFovRel = Math.Max(sum.MaxFovRel, fovRel);
        sum.MaxProbFactor = Math.Max(sum.MaxProbFactor, probFactor);
        sum.Table.Append(CultureInfo.InvariantCulture,
            $"{label} m={s.NumMatches}/{golden.GetProperty("num_matches").GetInt32()} raDec={raDec:G3}\" roll={dRoll:G3}° fovRel={fovRel:G3} p={s.Prob:G17}/{gProb:G17} patterns={patternsChecked}\n");

        if (raDec > RaDecTolArcsec) sum.Failures.Add($"{label}: RA/Dec off by {raDec:G4}\"");
        if (dRoll > RollTolDeg) sum.Failures.Add($"{label}: roll off by {dRoll:G4}°");
        if (fovRel > FovTolRel) sum.Failures.Add($"{label}: fov off by {fovRel:G4} relative");
        if (probFactor > ProbTolFactor) sum.Failures.Add($"{label}: prob {s.Prob:G4} vs oracle {gProb:G4}");
    }

    private static double WrapDeg(double d)
    {
        d %= 360.0;
        if (d > 180.0) d -= 360.0;
        if (d < -180.0) d += 360.0;
        return d;
    }

    /// <summary>Writes a gate summary next to the test binaries (bin/, git-ignored) for the step report.</summary>
    public static void WriteReport(string name, Summary sum)
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, $"gate-{name}.txt"), sum.Render());
    }
}
