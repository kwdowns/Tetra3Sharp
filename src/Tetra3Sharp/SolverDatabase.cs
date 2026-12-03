// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.
// Ported to C# from tetra3 0.14.0 (src/solver/mod.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers.Binary;
using Microsoft.Extensions.Logging;
using Tetra3Sharp.Catalogs;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;

using Tetra3Sharp.CentroidExtraction;
using Tetra3Sharp.Scratch;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp;

/// <summary>
/// Complete solver database: a spatial star catalog (brightness-sorted), precomputed unit vectors,
/// and a pattern hash table for fast geometric matching (<c>solver/mod.rs</c>), plus generation from
/// a star catalog and the T3DB file codec (<c>solver/database.rs</c>).
/// </summary>
/// <remarks>
/// <para>
/// Database generation closely follows tetra3's <c>generate_database()</c> algorithm:
/// </para>
/// <list type="number">
/// <item>Load stars, apply magnitude cut, sort by brightness.</item>
/// <item>Build spatial index for fast cone queries.</item>
/// <item>For each FOV scale, distribute lattice fields over the sky.</item>
/// <item>In each field, generate 4-star patterns (brightest first) and hash them.</item>
/// </list>
/// <para>
/// C# differences:
/// </para>
/// <list type="bullet">
/// <item>The fields are settable, like Rust's <c>pub</c> fields, and the constructor checks nothing
/// (serde's derived <c>Deserialize</c> doesn't either); <see cref="Validate()"/> is the check.</item>
/// <item>Logging goes to <see cref="Tetra3Logging.Logger"/> (none by default), including the deprecation
/// warning Rust logs when it loads a format-1 file (tetra3 0.13 and earlier, or the headerless pre-0.13
/// payload). Such files load as in Rust; <see cref="ToBytes"/> and <see cref="SaveToFile"/> write format 2.</item>
/// <item>The Hipparcos generator (Rust feature <c>hipparcos</c>) is always available
/// (<see cref="GenerateFromHipparcos"/>).</item>
/// </list>
/// </remarks>
public sealed partial class SolverDatabase : IDisposable
{
    /// <summary>
    /// Hard ceiling on lattice points per FOV scale during generation. The count scales as
    /// <c>oversampling / fov²</c>, so a tiny-but-valid <c>min_fov_deg</c> (e.g. 0.1° at the default
    /// oversampling of 100 → ~5×10⁸ points ≈ 6 GB) would otherwise exhaust memory with no diagnostic.
    /// 10⁸ points (1.2 GB) is far beyond any published tetra3-style database.
    /// </summary>
    internal const long MaxLatticePoints = 100_000_000;

    /// <summary>Magic prefix of a serialized database (<see cref="ToBytes"/> / <see cref="SaveToFile"/>).</summary>
    internal static ReadOnlySpan<byte> DbMagic => "T3DB"u8;

    /// <summary>
    /// Current serialized-database format version, written after the magic as a little-endian
    /// <c>u16</c>. 2: the pattern table as an occupancy bitmap + packed entries
    /// (<see cref="PatternWire"/>).
    /// </summary>
    internal const ushort DbFormatVersion = 2;

    /// <summary>Gaia DR3 reference epoch, the default proper-motion year for <see cref="GenerateFromGaia"/>.</summary>
    private const double GaiaDefaultPmYear = 2016.0;

    internal SolverDatabase(
        StarCatalog starCatalog,
        Vec3f[] starVectors,
        long[] starCatalogIds,
        PatternCatalog patternCatalog,
        DatabaseProperties props)
    {
        StarCatalog = starCatalog;
        StarVectors = starVectors;
        StarCatalogIds = starCatalogIds;
        PatternCatalog = patternCatalog;
        Props = props;
    }

    /// <summary>Spatial star catalog. Stars are sorted brightest-first so that index order equals brightness order.</summary>
    internal StarCatalog StarCatalog { get; set; }

    /// <summary>
    /// Precomputed ICRS unit vectors for each star, matching the star catalog's ordering:
    /// <c>x = cos(ra)cos(dec), y = sin(ra)cos(dec), z = sin(dec)</c>.
    /// </summary>
    internal Vec3f[] StarVectors { get; set; }

    /// <summary>Original catalog IDs (e.g. Gaia source_id) for each star.</summary>
    internal long[] StarCatalogIds { get; set; }

    /// <summary>
    /// Pattern hash table (open addressing, quadratic probing). Each slot packs the 4 star indices,
    /// largest edge angle, and a 16-bit key hash prefilter.
    /// </summary>
    internal PatternCatalog PatternCatalog { get; set; }

    /// <summary>Database generation parameters.</summary>
    internal DatabaseProperties Props { get; set; }

    // ── Sky geometry utilities ──

    /// <summary>Approximate number of FOV-sized fields needed to tile the full sky.</summary>
    internal static long NumFieldsForSky(float fovRad)
    {
        // Solid angle of a cone with half-angle fov/2: 2π(1 − cos(fov/2))
        // Full sky: 4π steradians
        float halfFov = fovRad / 2.0f;
        float coneSolidAngle = 2.0f * MathF.PI * (1.0f - MathF.Cos(halfFov));
        if (coneSolidAngle <= 0.0f) return 1;
        long n = (long)RustMath.ToU64Sat(MathF.Ceiling(4.0f * MathF.PI / coneSolidAngle));
        return Math.Max(n, 1);
    }

    /// <summary>
    /// Minimum angular separation between stars for a given FOV and star density. This is the
    /// "cluster buster" that prevents dense star clusters from dominating the pattern budget. The
    /// solver applies the same constraint to image centroids so its thinning mirrors database generation.
    /// </summary>
    internal static float SeparationForDensity(float fovRad, uint starsPerFov) =>
        // Area of a FOV circle ≈ π(fov/2)². With N uniformly distributed stars,
        // average spacing ≈ (fov/2) * sqrt(π/N).
        fovRad / 2.0f * MathF.Sqrt(MathF.PI / starsPerFov);

    /// <summary>
    /// Generate N approximately-uniform points on the unit sphere using the Fibonacci sphere lattice
    /// (golden spiral). Computed in f64, stored as f32.
    /// </summary>
    internal static Vec3f[] FibonacciSphereLattice(int n)
    {
        double goldenRatio = (1.0 + Math.Sqrt(5.0)) / 2.0;
        var points = new Vec3f[n];
        for (int i = 0; i < n; i++)
        {
            // z uniformly spaced from ~+1 to ~-1
            double z = 1.0 - (((2.0 * i) + 1.0) / n);
            double r = Math.Sqrt(1.0 - (z * z));
            double theta = 2.0 * Math.PI * i / goldenRatio;
            double x = r * Math.Cos(theta);
            double y = r * Math.Sin(theta);
            points[i] = new Vec3f((float)x, (float)y, (float)z);
        }
        return points;
    }

    // ── Database generation ──

    /// <summary>
    /// Generate a solver database from a Gaia binary catalog file: a <c>.bin</c> file in the compact
    /// GDR3 format (header magic <c>GDR3</c>). Negative source_ids indicate Hipparcos gap-fill stars
    /// from the merged catalog.
    /// </summary>
    public static SolverDatabase GenerateFromGaia(string catalogPath, GenerateDatabaseConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (Log.For(LogLevel.Information) is { } log) Log.LoadingGaia(log, catalogPath);
        GaiaStar[] gaiaStars = GaiaCatalog.LoadGaiaBinary(catalogPath);
        if (Log.For(LogLevel.Information) is { } loadedLog) Log.LoadedGaia(loadedLog, gaiaStars.Length);
        var stars = new CatalogStar[gaiaStars.Length];
        for (int i = 0; i < gaiaStars.Length; i++)
        {
            stars[i] = StarConversions.FromGaia(gaiaStars[i], config.EpochProperMotionYear);
        }
        return GenerateFromStarList(stars, config, GaiaDefaultPmYear);
    }

    /// <summary>
    /// Generate a database from any star list (<c>generate_from_star_list</c>), for catalogues other
    /// than Gaia. The positions must already be at the epoch the solves will use. The list is copied,
    /// then sorted brightest-first and cut at the magnitude limit. <paramref name="defaultPmYear"/>
    /// is recorded as the proper-motion epoch when <see cref="GenerateDatabaseConfig.EpochProperMotionYear"/>
    /// is null (tetra3 passes 2016.0 for Gaia and 1991.25 for Hipparcos).
    /// </summary>
    /// <exception cref="Tetra3Exception">An invalid config, or a lattice over the size limit.</exception>
    public static SolverDatabase GenerateFromStarList(IReadOnlyList<CatalogStar> stars, GenerateDatabaseConfig config, double defaultPmYear = GaiaDefaultPmYear)
    {
        ArgumentNullException.ThrowIfNull(stars);
        var copy = new CatalogStar[stars.Count];
        for (int i = 0; i < copy.Length; i++) copy[i] = stars[i];
        return GenerateFromStarList(copy, config, defaultPmYear);
    }

    /// <summary>
    /// Core database generation from a pre-converted list of generic stars (taken over and reordered).
    /// <paramref name="defaultPmYear"/> is used as the proper motion epoch when
    /// <c>config.EpochProperMotionYear</c> is null.
    /// </summary>
    /// <exception cref="Tetra3Exception">An invalid config, or a lattice over <see cref="MaxLatticePoints"/>.</exception>
    internal static SolverDatabase GenerateFromStarList(CatalogStar[] stars, GenerateDatabaseConfig config, double defaultPmYear)
    {
        ArgumentNullException.ThrowIfNull(stars);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        float maxFov = RustMath.ToRadians(config.MaxFovDeg);
        float minFov = config.MinFovDeg is float minDeg ? RustMath.ToRadians(minDeg) : maxFov;

        uint patternBins = RustMath.ToU32Sat(RustMath.RoundHalfAway(0.25f / config.PatternMaxError));
        ILogger? log = Log.For(LogLevel.Information);
        if (log is not null) Log.PatternBins(log, patternBins, config.PatternMaxError);

        double? epochPmYear = config.EpochProperMotionYear;
        if (log is not null) Log.ProperMotionEpoch(log, Log.RustDebug(epochPmYear));

        // Sort by brightness (ascending magnitude = brightest first); stable, NaN compares Equal.
        StableSort.Sort(stars.AsSpan(), default(StarByMag));

        // Determine magnitude cutoff
        float starMaxMagnitude = config.StarMaxMagnitude
            ?? ComputeMagnitudeCutoff(stars, minFov, config.VerificationStarsPerFov);

        // Apply magnitude cut
        int kept = 0;
        for (int i = 0; i < stars.Length; i++)
        {
            if (stars[i].Mag <= starMaxMagnitude) stars[kept++] = stars[i];
        }
        if (log is not null) Log.KeptStars(log, kept, stars.Length, starMaxMagnitude);
        Array.Resize(ref stars, kept);

        int numStars = stars.Length;

        // Precompute unit vectors and save catalog IDs before building the spatial index
        var starVectors = new Vec3f[numStars];
        long[] starCatalogIds = new long[numStars];
        for (int i = 0; i < numStars; i++)
        {
            starVectors[i] = stars[i].UVec();
            starCatalogIds[i] = stars[i].Id;
        }

        // Build spatial catalog (stars are already brightness-sorted)
        var starCatalog = new StarCatalog(config.CatalogNside, stars);
        if (log is not null) Log.BuiltStarCatalog(log, config.CatalogNside);

        // ── Determine FOV scales for pattern generation ──
        float fovRatio = maxFov / minFov;
        long fovDivisions;
        if (fovRatio < MathF.Sqrt(config.MultiscaleStep))
        {
            fovDivisions = 1;
        }
        else
        {
            float logRatio = MathF.Log(fovRatio) / MathF.Log(config.MultiscaleStep);
            fovDivisions = (long)RustMath.ToU64Sat(MathF.Ceiling(logRatio)) + 1;
        }

        float[] patternFovs;
        if (fovDivisions <= 1)
        {
            patternFovs = [maxFov];
        }
        else
        {
            patternFovs = new float[fovDivisions];
            for (int i = 0; i < patternFovs.Length; i++)
            {
                float t = i / (float)(fovDivisions - 1);
                patternFovs[i] = MathF.Exp(MathF.Log(minFov) + (t * (MathF.Log(maxFov) - MathF.Log(minFov))));
            }
        }

        if (log is not null)
        {
            float[] fovsDeg = new float[patternFovs.Length];
            for (int i = 0; i < fovsDeg.Length; i++) fovsDeg[i] = RustMath.ToDegrees(patternFovs[i]);
            Log.GeneratingPatterns(log, patternFovs.Length, Log.RustDebug(fovsDeg));
        }

        // ── Generate patterns across all FOV scales ──
        // A pattern is its four ascending star indices, packed most significant first so the numeric
        // order of the key is the lexicographic order of the [u32; 4].
        var patternSet = new HashSet<UInt128>();
        var nearby = new StarIndexBuffer(64);
        var field = new StarIndexBuffer(1024);
        var fieldPatternStars = new List<int>(256);
        var combos = new BreadthFirstCombinations(Pattern.PatternSize);
        Span<int> combo = stackalloc int[Pattern.PatternSize];
        Span<uint> pat = stackalloc uint[Pattern.PatternSize];

        // Process FOVs from largest to smallest (reversed like tetra3)
        for (int fi = patternFovs.Length - 1; fi >= 0; fi--)
        {
            float patternFov = patternFovs[fi];
            float patternStarsSeparation = fovDivisions <= 1
                ? SeparationForDensity(minFov, config.VerificationStarsPerFov)
                : SeparationForDensity(patternFov, config.VerificationStarsPerFov);
            if (log is not null) Log.ClusterBusterSeparation(log, RustMath.ToDegrees(patternFov), RustMath.ToDegrees(patternStarsSeparation));

            // ── Cluster buster: select well-separated pattern stars ──
            bool[] keepForPatterns = new bool[numStars];
            for (int starInd = 0; starInd < numStars; starInd++)
            {
                // Check if any already-kept star is too close
                starCatalog.QueryIndicesFromUvecCached(starVectors[starInd], patternStarsSeparation, starVectors, nearby);
                bool occupied = false;
                foreach (int idx in nearby.AsSpan())
                {
                    if (keepForPatterns[idx])
                    {
                        occupied = true;
                        break;
                    }
                }
                if (!occupied) keepForPatterns[starInd] = true;
            }
            if (log is not null) Log.PatternStarsAtFov(log, keepForPatterns.Count(k => k));
            long totalAdded = 0;

            // ── Distribute lattice fields and generate patterns ──
            float fovAngle = patternFov / 2.0f;
            long nFields = SaturatingMul(NumFieldsForSky(patternFov), config.LatticeFieldOversampling);
            if (nFields > MaxLatticePoints)
            {
                throw Tetra3Exception.InvalidInput(
                    $"lattice would need {nFields} field centers at FOV {RustMath.ToDegrees(patternFov):F3}° "
                    + $"(limit {MaxLatticePoints}); raise min_fov_deg or lower lattice_field_oversampling");
            }

            Vec3f[] latticePoints = FibonacciSphereLattice((int)nFields);

            foreach (Vec3f center in latticePoints)
            {
                // Find pattern stars within this lattice field
                starCatalog.QueryIndicesFromUvecCached(center, fovAngle, starVectors, field);

                // Keep only pattern-eligible stars, in brightness order (query results are sorted
                // indices, and indices are brightness ranks).
                fieldPatternStars.Clear();
                foreach (int idx in field.AsSpan())
                {
                    if (keepForPatterns[idx]) fieldPatternStars.Add(idx);
                }

                if (fieldPatternStars.Count < Pattern.PatternSize) continue;

                // Generate 4-star combinations, brightest first
                uint patternsThisField = 0;
                combos.Reset(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(fieldPatternStars));
                while (combos.MoveNext(combo))
                {
                    for (int k = 0; k < Pattern.PatternSize; k++) pat[k] = (uint)combo[k];
                    StableSort.InsertionSort(pat, default(UIntAscending)); // canonical ordering for dedup
                    if (patternSet.Add(PackPattern(pat)))
                    {
                        totalAdded++;
                        if (log is not null && patternSet.Count % 100_000 == 0) Log.GeneratedSoFar(log, patternSet.Count);
                    }
                    patternsThisField++;
                    if (patternsThisField >= config.PatternsPerLatticeField) break;
                }
            }
            if (log is not null) Log.AddedPatterns(log, totalAdded, patternSet.Count);
        }

        // Sort so the table layout is a pure function of the input: HashSet iteration order varies,
        // and hash-chain order feeds the candidate order of a solve. The keys are distinct, so the
        // unstable sort's order is fully determined.
        UInt128[] patternList = new UInt128[patternSet.Count];
        patternSet.CopyTo(patternList);
        patternSet.Clear();
        Array.Sort(patternList);
        if (log is not null) Log.TotalPatterns(log, patternList.Length);

        // ── Build hash table ──
        // Use quadratic probing. Table size = next_prime(2 * num_patterns).
        ulong catalogLength64 = Pattern.NextPrime(2 * (ulong)patternList.Length);
        if (catalogLength64 > int.MaxValue)
        {
            throw Tetra3Exception.InvalidInput($"pattern table of {catalogLength64} slots does not fit in memory");
        }
        int catalogLength = (int)catalogLength64;
        if (log is not null) Log.HashTableSize(log, catalogLength64, (double)patternList.Length / (double)catalogLength64);

        var items = new (ulong HashIndex, PatternEntry Entry)[patternList.Length];
        Span<Vec3f> vectors = stackalloc Vec3f[Pattern.PatternSize];
        Span<float> edgeAngles = stackalloc float[Pattern.NumEdges];
        Span<float> edgeRatios = stackalloc float[Pattern.NumEdgeRatios];
        Span<uint> pkey = stackalloc uint[Pattern.NumEdgeRatios];
        for (int p = 0; p < patternList.Length; p++)
        {
            UnpackPattern(patternList[p], pat);

            // Get the 4 star vectors
            for (int k = 0; k < Pattern.PatternSize; k++) vectors[k] = starVectors[pat[k]];

            // Compute edge angles, ratios, and pattern key
            Pattern.ComputeSortedEdgeAngles(vectors, edgeAngles);
            float largestAngle = edgeAngles[Pattern.NumEdges - 1];
            Pattern.ComputeEdgeRatios(edgeAngles, edgeRatios);
            Pattern.ComputePatternKey(edgeRatios, patternBins, pkey);
            ulong pkeyHash = Pattern.ComputePatternKeyHash(pkey, patternBins);
            ulong hidx = Pattern.HashToIndex(pkeyHash, catalogLength64);

            // Sort pattern by centroid distance for canonical ordering
            Pattern.SortPatternByCentroidDistance(pat, starVectors);

            items[p] = (hidx, new PatternEntry(pat, largestAngle, (ushort)(pkeyHash & 0xFFFF)));
        }
        PatternCatalog patternCatalog = PatternCatalog.Build(catalogLength, items);
        if (log is not null)
        {
            Log.GenerationComplete(log);
            // size_of::<Star>(): i64 id + three f32, padded to 8-byte alignment.
            Log.StarTable(log, numStars, (long)numStars * 24);
            Log.PatternCatalogSize(log, catalogLength, patternCatalog.HeapBytes);
        }

        var props = new DatabaseProperties
        {
            PatternBins = patternBins,
            PatternMaxError = config.PatternMaxError,
            MaxFovRad = maxFov,
            MinFovRad = minFov,
            StarMaxMagnitude = starMaxMagnitude,
            NumPatterns = (uint)patternList.Length,
            EpochEquinox = 2000, // ICRS ≈ J2000
            EpochProperMotionYear = (float)(epochPmYear ?? defaultPmYear),
            VerificationStarsPerFov = config.VerificationStarsPerFov,
            LatticeFieldOversampling = config.LatticeFieldOversampling,
            PatternsPerLatticeField = config.PatternsPerLatticeField,
        };

        return new SolverDatabase(starCatalog, starVectors, starCatalogIds, patternCatalog, props);
    }

    // ── Magnitude cutoff computation ──

    /// <summary>
    /// Automatically compute the magnitude cutoff based on required star density. Follows tetra3's
    /// approach: find the cutoff that gives enough stars to fill verification_stars_per_fov in each FOV.
    /// <paramref name="stars"/> is sorted brightest first.
    /// </summary>
    internal static float ComputeMagnitudeCutoff(ReadOnlySpan<CatalogStar> stars, float minFov, uint verificationStarsPerFov)
    {
        if (stars.IsEmpty) return 10.0f;

        long numFovs = NumFieldsForSky(minFov);
        // Total stars needed across the sky, with tetra3's empirical fudge factor
        ulong totalStarsNeeded = RustMath.ToU64Sat((double)numFovs * verificationStarsPerFov * 0.7);

        // Need all stars in the catalog
        if (totalStarsNeeded >= (ulong)stars.Length) return stars[^1].Mag;

        // The cutoff is the magnitude of the N-th star.
        return stars[(int)totalStarsNeeded].Mag;
    }

    // ── Serialization ──

    /// <summary>
    /// Serialize the database: a 6-byte header (<c>"T3DB"</c> + format version) followed by the
    /// postcard payload. See <see cref="FromBytes(ReadOnlySpan{byte})"/>.
    /// </summary>
    public byte[] ToBytes()
    {
        var w = new PostcardWriter(EstimateSize());
        w.WriteRaw(DbMagic);
        Span<byte> ver = w.GetSpan(2);
        BinaryPrimitives.WriteUInt16LittleEndian(ver, DbFormatVersion);
        WritePayload(w);
        return w.ToArray();
    }

    /// <summary>The postcard payload alone (the derived <c>Serialize</c> of the Rust struct), without the header.</summary>
    internal byte[] ToPayloadBytes()
    {
        var w = new PostcardWriter(EstimateSize());
        WritePayload(w);
        return w.ToArray();
    }

    /// <summary>
    /// Decode a database produced by <see cref="ToBytes"/> — the current format or version 1 (tetra3
    /// 0.13 and earlier; also the bare pre-header payload, detected by the missing magic) — and check
    /// its invariants with <see cref="Validate()"/>. Version 1 is deprecated in tetra3 0.14: it still
    /// loads; re-save to upgrade. The pattern table's packed section is copied out of
    /// <paramref name="bytes"/>.
    /// </summary>
    /// <exception cref="Tetra3Exception">
    /// <see cref="Tetra3ErrorKind.InvalidInput"/> on a truncated header, an unsupported format
    /// version, an inconsistent pattern table or a failed validation;
    /// <see cref="Tetra3ErrorKind.Postcard"/> on a truncated or corrupt payload.
    /// </exception>
    public static SolverDatabase FromBytes(ReadOnlySpan<byte> bytes) => Decode(bytes, null);

    /// <summary>
    /// <see cref="FromBytes(ReadOnlySpan{byte})"/>, taking ownership of the buffer (Rust <c>from_vec</c>): a current-format
    /// database keeps it as the pattern table's storage rather than copying the table out of it. The
    /// whole buffer stays alive with the database. A format-1 table is always rebuilt (not shared).
    /// </summary>
    public static SolverDatabase FromArray(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Decode(bytes, bytes);
    }

    /// <summary>Save the database to a file (T3DB v2).</summary>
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
        if (Log.For(LogLevel.Information) is { } log) Log.SavedDatabase(log, path, bytes.Length);
    }

    /// <summary>
    /// Load a database file written by <see cref="SaveToFile"/> (or by tetra3 0.13 and earlier, including
    /// a legacy pre-header file). See <see cref="FromBytes(ReadOnlySpan{byte})"/>. The
    /// decoded database is checked with <see cref="Validate()"/>, so a corrupt, truncated, or tampered
    /// file fails here with a descriptive error instead of failing mid-solve.
    /// </summary>
    public static SolverDatabase LoadFromFile(string path)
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
        SolverDatabase db = FromArray(bytes);
        if (Log.For(LogLevel.Information) is { } log) Log.LoadedDatabase(log, db.StarCatalog.Count, db.Props.NumPatterns);
        return db;
    }

    /// <summary>
    /// Check the cross-field invariants the solver relies on but decoding cannot: every structure
    /// decodes independently, so a file that parses cleanly can still carry pattern entries indexing
    /// past the star table, a spatial index inconsistent with its stars, or properties that blow up
    /// the key-enumeration bounds. Called by <see cref="LoadFromFile(string)"/> and the other decoders.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public void Validate() => Validate(scanPatternIndices: true);

    /// <summary>
    /// <see cref="Validate()"/>, optionally without the pass over every pattern entry's star indices.
    /// The T3M loader skips it (it reads every entry, faulting in the whole section) and checks the
    /// stored largest index instead (<see cref="StarDbFile"/>).
    /// </summary>
    internal void Validate(bool scanPatternIndices, int workers = 1)
    {
        StarCatalog.Validate();

        int nStars = StarCatalog.Count;
        if (StarVectors.Length != nStars || StarCatalogIds.Length != nStars)
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: star_vectors ({StarVectors.Length}) / star_catalog_ids ({StarCatalogIds.Length}) must both match "
                + $"the star catalog ({nStars} stars)");
        }

        DatabaseProperties p = Props;
        if (!(float.IsFinite(p.PatternMaxError) && p.PatternMaxError > 0.0f && p.PatternMaxError <= 0.25f))
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: props.pattern_max_error must be in (0, 0.25], got {p.PatternMaxError}");
        }
        // Generation always derives bins from the error tolerance; a file claiming a different (huge)
        // bin count inflates the solver's 5-D candidate-key enumeration without bound.
        uint expectedBins = RustMath.ToU32Sat(RustMath.RoundHalfAway(0.25f / p.PatternMaxError));
        if (p.PatternBins != expectedBins)
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: props.pattern_bins ({p.PatternBins}) inconsistent with "
                + $"pattern_max_error {p.PatternMaxError} (expected {expectedBins})");
        }
        bool fovOk = float.IsFinite(p.MaxFovRad)
            && p.MaxFovRad > 0.0f
            && p.MaxFovRad < MathF.PI
            && float.IsFinite(p.MinFovRad)
            && p.MinFovRad > 0.0f
            && p.MinFovRad <= p.MaxFovRad;
        if (!fovOk)
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: props FOV range [{p.MinFovRad}, {p.MaxFovRad}] rad must be finite, positive, "
                + "ordered, and below π");
        }
        if (p.VerificationStarsPerFov == 0)
        {
            throw Tetra3Exception.InvalidInput("SolverDatabase: props.verification_stars_per_fov must be >= 1");
        }
        if (p.NumPatterns > (ulong)PatternCatalog.Length)
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: props.num_patterns ({p.NumPatterns}) exceeds the pattern table size ({PatternCatalog.Length})");
        }

        // Every occupied entry is indexed straight into star_vectors during hash probing — before any
        // filter can reject it — so the largest index in the packed section must be in range.
        if (scanPatternIndices && PatternCatalog.MaxStarIndex(workers) is uint max && max >= (uint)nStars)
        {
            throw Tetra3Exception.InvalidInput(
                $"SolverDatabase: pattern entry references star index past the {nStars}-star table");
        }
    }

    // ── Codec internals ──

    /// <summary>
    /// <paramref name="owner"/>: the array <paramref name="bytes"/> is, to share as the packed
    /// section's storage; <c>null</c> copies the section.
    /// </summary>
    private static SolverDatabase Decode(ReadOnlySpan<byte> bytes, byte[]? owner, int workers = 1)
    {
        ushort version;
        int payloadStart;
        if (bytes.StartsWith(DbMagic))
        {
            ReadOnlySpan<byte> rest = bytes[DbMagic.Length..];
            if (rest.Length < 2)
            {
                throw Tetra3Exception.InvalidInput("database header truncated after the magic");
            }
            version = BinaryPrimitives.ReadUInt16LittleEndian(rest);
            payloadStart = 6;
        }
        else
        {
            // Legacy (pre-header) file: the whole buffer is a v1 payload. A legacy payload starting
            // with the magic bytes would need nside = 0x54 followed by n_lat = 0x33, which Validate()
            // rejects (n_lat must be 3·nside), so misdetection cannot load.
            version = 1;
            payloadStart = 0;
        }
        if (version is not (1 or DbFormatVersion))
        {
            throw Tetra3Exception.InvalidInput(
                $"unsupported database format version {version} (this crate reads versions 1 and {DbFormatVersion})");
        }

        SolverDatabase db = DecodePayload(bytes[payloadStart..], version, owner, payloadStart);
        db.Validate(scanPatternIndices: true, workers);
        if (version == 1 && Log.For(LogLevel.Warning) is { } log) Log.FormatOneLoaded(log);
        return db;
    }

    /// <summary>
    /// The v2 payload (<c>SolverDatabaseV2</c>), with the pattern table's sections borrowed from the
    /// input, or the v1 payload (<c>SolverDatabaseV1</c>, the same but for the pattern table, see
    /// <see cref="ReadDensePatternTableV1"/>). <paramref name="ownerOffset"/> is the payload's offset
    /// in <paramref name="owner"/>.
    /// </summary>
    private static SolverDatabase DecodePayload(ReadOnlySpan<byte> payload, ushort version, byte[]? owner, int ownerOffset)
    {
        var r = new PostcardReader(payload);

        // star_catalog
        uint nside = r.ReadU32();
        uint nLat = r.ReadU32();
        uint nLon = r.ReadU32();
        // Star: zigzag i64 (≥ 1 byte) + 3 × f32.
        int nStars = r.ReadSeqLength(13);
        if (nStars < 0) FailOverlongSeq(ref r, ReadStar);
        var stars = new CatalogStar[nStars];
        for (int i = 0; i < stars.Length; i++) stars[i] = ReadStar(ref r);
        uint[] cellOffsets = ReadU32Vec(ref r);
        uint[] starIndices = ReadU32Vec(ref r);
        var starCatalog = StarCatalog.FromRawParts(nside, nLat, nLon, stars, cellOffsets, starIndices);

        // star_vectors
        int nVectors = r.ReadSeqLength(12);
        if (nVectors < 0) FailOverlongSeq(ref r, ReadVec3f);
        var starVectors = new Vec3f[nVectors];
        for (int i = 0; i < starVectors.Length; i++) starVectors[i] = ReadVec3f(ref r);

        // star_catalog_ids
        int nIds = r.ReadSeqLength(1);
        if (nIds < 0) FailOverlongSeq(ref r, ReadI64);
        long[] starCatalogIds = new long[nIds];
        for (int i = 0; i < starCatalogIds.Length; i++) starCatalogIds[i] = r.ReadI64();

        // pattern_catalog: v2 (n_slots, bitmap, packed); v1 a dense Vec<PatternEntry>
        PatternEntry[]? dense = null;
        ulong nSlots = 0;
        ReadOnlySpan<byte> bitmap = default;
        ReadOnlySpan<byte> packed = default;
        int packedOffset = 0;
        if (version == 1)
        {
            dense = ReadDensePatternTableV1(ref r);
        }
        else
        {
            nSlots = r.ReadU64();
            bitmap = r.ReadBytes();
            packed = r.ReadBytes(out packedOffset);
        }

        // props
        var props = new DatabaseProperties
        {
            PatternBins = r.ReadU32(),
            PatternMaxError = r.ReadF32(),
            MaxFovRad = r.ReadF32(),
            MinFovRad = r.ReadF32(),
            StarMaxMagnitude = r.ReadF32(),
            NumPatterns = r.ReadU32(),
            EpochEquinox = r.ReadU16(),
            EpochProperMotionYear = r.ReadF32(),
            VerificationStarsPerFov = r.ReadU32(),
            LatticeFieldOversampling = r.ReadU32(),
            PatternsPerLatticeField = r.ReadU32(),
        };

        if (dense is not null)
        {
            return new SolverDatabase(starCatalog, starVectors, starCatalogIds, PatternCatalog.FromDense(dense), props);
        }

        // The pattern table is unpacked after the whole payload decoded, as Rust's into_db does.
        byte[]? copy = owner is null ? packed.ToArray() : null;
        int start = ownerOffset + packedOffset;
        int len = packed.Length;
        PatternCatalog patternCatalog = PatternWire.Unpack(
                nSlots,
                bitmap,
                packed,
                () => owner is not null ? PackedStore.Shared(owner, start, len) : PackedStore.Owned(copy!),
                out string? error)
            ?? throw Tetra3Exception.InvalidInput(error!);

        return new SolverDatabase(starCatalog, starVectors, starCatalogIds, patternCatalog, props);
    }

    private static uint[] ReadU32Vec(ref PostcardReader r)
    {
        int n = r.ReadSeqLength(1);
        if (n < 0) FailOverlongSeq(ref r, ReadU32);
        uint[] v = new uint[n];
        for (int i = 0; i < v.Length; i++) v[i] = r.ReadU32();
        return v;
    }

    private delegate T ElementReader<T>(ref PostcardReader r);

    private static CatalogStar ReadStar(ref PostcardReader r)
    {
        long id = r.ReadI64();
        float ra = r.ReadF32();
        float dec = r.ReadF32();
        float mag = r.ReadF32();
        return new CatalogStar(id, ra, dec, mag);
    }

    private static Vec3f ReadVec3f(ref PostcardReader r)
    {
        float x = r.ReadF32();
        float y = r.ReadF32();
        float z = r.ReadF32();
        return new Vec3f(x, y, z);
    }

    private static long ReadI64(ref PostcardReader r) => r.ReadI64();

    private static uint ReadU32(ref PostcardReader r) => r.ReadU32();

    /// <summary>
    /// A sequence claimed more elements than the bytes left can hold. Postcard decodes element by
    /// element, so the first element that fails decides the error; decode (and discard) elements until
    /// one throws. Each element consumes at least one byte, so this always ends in a throw.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void FailOverlongSeq<T>(ref PostcardReader r, ElementReader<T> read)
    {
        while (true) read(ref r);
    }

    /// <summary>The derived <c>Serialize</c> of <c>SolverDatabase</c>, field by field.</summary>
    private void WritePayload(PostcardWriter w)
    {
        // star_catalog
        w.WriteU32(StarCatalog.Nside);
        w.WriteU32(StarCatalog.NLat);
        w.WriteU32(StarCatalog.NLon);
        ReadOnlySpan<CatalogStar> stars = StarCatalog.Stars;
        w.WriteUsize(stars.Length);
        foreach (CatalogStar s in stars)
        {
            w.WriteI64(s.Id);
            w.WriteF32(s.RaRad);
            w.WriteF32(s.DecRad);
            w.WriteF32(s.Mag);
        }
        WriteU32Vec(w, StarCatalog.CellOffsets);
        WriteU32Vec(w, StarCatalog.StarIndices);

        // star_vectors
        w.WriteUsize(StarVectors.Length);
        foreach (Vec3f v in StarVectors)
        {
            w.WriteF32(v.X);
            w.WriteF32(v.Y);
            w.WriteF32(v.Z);
        }

        // star_catalog_ids
        w.WriteUsize(StarCatalogIds.Length);
        foreach (long id in StarCatalogIds) w.WriteI64(id);

        // pattern_catalog
        PatternWire.Write(w, PatternCatalog);

        // props
        DatabaseProperties p = Props;
        w.WriteU32(p.PatternBins);
        w.WriteF32(p.PatternMaxError);
        w.WriteF32(p.MaxFovRad);
        w.WriteF32(p.MinFovRad);
        w.WriteF32(p.StarMaxMagnitude);
        w.WriteU32(p.NumPatterns);
        w.WriteU16(p.EpochEquinox);
        w.WriteF32(p.EpochProperMotionYear);
        w.WriteU32(p.VerificationStarsPerFov);
        w.WriteU32(p.LatticeFieldOversampling);
        w.WriteU32(p.PatternsPerLatticeField);
    }

    private static void WriteU32Vec(PostcardWriter w, ReadOnlySpan<uint> values)
    {
        w.WriteUsize(values.Length);
        foreach (uint v in values) w.WriteU32(v);
    }

    private int EstimateSize()
    {
        long n = StarCatalog.Count;
        long est = 64 + (n * 40) + ((long)StarCatalog.CellOffsets.Length * 5)
            + ((PatternCatalog.Length + 63L) / 64 * 8) + PatternCatalog.PackedBytes.Length;
        return (int)Math.Min(est, Array.MaxLength);
    }

    // ── Generation helpers ──

    private static long SaturatingMul(long a, uint b)
    {
        long r;
        try
        {
            r = checked(a * b);
        }
        catch (OverflowException)
        {
            r = long.MaxValue;
        }
        return r;
    }

    private static UInt128 PackPattern(ReadOnlySpan<uint> p) =>
        new(((ulong)p[0] << 32) | p[1], ((ulong)p[2] << 32) | p[3]);

    private static void UnpackPattern(UInt128 key, Span<uint> p)
    {
        ulong hi = (ulong)(key >> 64);
        ulong lo = (ulong)key;
        p[0] = (uint)(hi >> 32);
        p[1] = (uint)hi;
        p[2] = (uint)(lo >> 32);
        p[3] = (uint)lo;
    }

    /// <summary><c>a.mag.partial_cmp(&amp;b.mag).unwrap_or(Equal)</c>.</summary>
    private readonly struct StarByMag : IComparer<CatalogStar>
    {
        public int Compare(CatalogStar x, CatalogStar y) => new PartialOrderF32().Compare(x.Mag, y.Mag);
    }

    private readonly struct UIntAscending : IComparer<uint>
    {
        public int Compare(uint x, uint y) => x.CompareTo(y);
    }
}
