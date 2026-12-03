// Ported to C# from tetra3 0.14.0 (src/starcatalog.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using Tetra3Sharp.Format;
using Tetra3Sharp.Numerics;

namespace Tetra3Sharp;

/// <summary>
/// Spatial star catalog optimized for fast cone (angular-radius) searches.
/// </summary>
/// <remarks>
/// <para>
/// Stars are binned on a custom HEALPix-style spherical grid: latitude is partitioned into
/// <c>3 * nside</c> bins in <c>z = sin(dec)</c>, and longitude into <c>4 * nside</c> bins in right
/// ascension, for a total of <c>12 * nside²</c> cells. Each cell maps to a compact slice of star
/// indices (CSR: <c>cellOffsets</c> + <c>starIndices</c>).
/// </para>
/// <para>
/// Query flow: compute the candidate cells intersecting the cone around a pointing direction, scan
/// only stars in those cells, and apply exact angular filtering with a dot-product threshold. This
/// keeps search time close to local star density instead of full-catalog size.
/// </para>
/// <para>
/// Queries write into a caller-owned <see cref="StarIndexBuffer"/> and allocate nothing themselves.
/// </para>
/// </remarks>
internal sealed class StarCatalog
{
    /// <summary>
    /// Largest <c>nside</c> accepted by the constructor (and enforced by <see cref="Validate"/>).
    /// The index allocates <c>12 * nside²</c> cells, so an unbounded value is a memory-exhaustion
    /// vector and overflows the <c>u32</c> cell arithmetic near <c>nside ≈ 19 000</c>. 1024 (12.6M
    /// cells) is far beyond any practical star-density need — the default is 16.
    /// </summary>
    public const uint MaxNside = 1024;

    private const float Pi = MathF.PI;
    private const float Tau = MathF.Tau;
    private const float FracPi2 = MathF.PI / 2f;

    // Field order mirrors the Rust struct (the postcard wire layout).
    private readonly uint _nside;
    private readonly uint _nLat;
    private readonly uint _nLon;
    private readonly SectionView<uint> _cellOffsets;
    private readonly SectionView<uint> _starIndices;

    // Star storage, one of two forms. Managed: `_stars` (as Rust). Sections (T3M):
    // structure-of-arrays views, `_stars` null and `_soa` set.
    private readonly CatalogStar[]? _stars;
    private readonly bool _soa;
    private readonly SectionView<long> _ids;
    private readonly SectionView<float> _ra;
    private readonly SectionView<float> _dec;
    private readonly SectionView<float> _mag;
    private readonly int _count;

    // Keeps the memory the section views point into alive (the mapped file); null for managed storage.
    private readonly object? _owner;
    private CatalogStar[]? _starsCache;

    /// <summary>
    /// <c>StarCatalog::new</c>: builds a catalog and spatial index, taking ownership of
    /// <paramref name="stars"/> (stored in the given order, not reordered).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Unless <c>1 ≤ nside ≤ MaxNside</c> (Rust panics).</exception>
    public StarCatalog(uint nside, CatalogStar[] stars)
    {
        ArgumentNullException.ThrowIfNull(stars);
        if (nside == 0 || nside > MaxNside)
        {
            throw new ArgumentOutOfRangeException(nameof(nside), nside, $"nside must be in [1, {MaxNside}], got {nside}");
        }

        uint nLat = 3 * nside;
        uint nLon = 4 * nside;
        int nCells = checked((int)nLat * (int)nLon);

        // Rust pushes each star index (in input order) onto a per-cell Vec and concatenates the
        // bins in cell order. A counting sort gives the identical CSR: within a cell, indices ascend.
        uint[] cellOf = new uint[stars.Length];
        uint[] cellOffsets = new uint[nCells + 1];
        for (int i = 0; i < stars.Length; i++)
        {
            uint cell = CellForRadec(nLat, nLon, stars[i].RaRad, stars[i].DecRad);
            cellOf[i] = cell;
            cellOffsets[cell + 1]++;
        }
        for (int c = 0; c < nCells; c++)
        {
            cellOffsets[c + 1] += cellOffsets[c];
        }

        uint[] starIndices = new uint[stars.Length];
        uint[] cursor = new uint[nCells];
        Array.Copy(cellOffsets, cursor, nCells);
        for (int i = 0; i < stars.Length; i++)
        {
            starIndices[cursor[cellOf[i]]++] = (uint)i;
        }

        _nside = nside;
        _nLat = nLat;
        _nLon = nLon;
        _stars = stars;
        _cellOffsets = cellOffsets;
        _starIndices = starIndices;
        _count = stars.Length;
    }

    private StarCatalog(uint nside, uint nLat, uint nLon, CatalogStar[] stars, uint[] cellOffsets, uint[] starIndices)
    {
        _nside = nside;
        _nLat = nLat;
        _nLon = nLon;
        _stars = stars;
        _cellOffsets = cellOffsets;
        _starIndices = starIndices;
        _count = stars.Length;
    }

    /// <summary>
    /// Assembles a catalog from raw fields without checking them — what serde deserialization does
    /// in Rust. Callers decoding a file must call <see cref="Validate"/> before querying.
    /// </summary>
    internal static StarCatalog FromRawParts(uint nside, uint nLat, uint nLon, CatalogStar[] stars, uint[] cellOffsets, uint[] starIndices)
    {
        ArgumentNullException.ThrowIfNull(stars);
        ArgumentNullException.ThrowIfNull(cellOffsets);
        ArgumentNullException.ThrowIfNull(starIndices);
        return new StarCatalog(nside, nLat, nLon, stars, cellOffsets, starIndices);
    }

    private StarCatalog(
        uint nside,
        uint nLat,
        uint nLon,
        SectionView<long> ids,
        SectionView<float> ra,
        SectionView<float> dec,
        SectionView<float> mag,
        SectionView<uint> cellOffsets,
        SectionView<uint> starIndices,
        object? owner)
    {
        _nside = nside;
        _nLat = nLat;
        _nLon = nLon;
        _soa = true;
        _ids = ids;
        _ra = ra;
        _dec = dec;
        _mag = mag;
        _count = ids.Length;
        _cellOffsets = cellOffsets;
        _starIndices = starIndices;
        _owner = owner;
    }

    /// <summary>
    /// A catalog over T3M sections (our own; not in Rust): the star fields as
    /// structure-of-arrays and the CSR grid, none of it copied. Like <see cref="FromRawParts"/>, this
    /// checks nothing else; callers must call <see cref="Validate"/>. <paramref name="owner"/> keeps
    /// the memory alive.
    /// </summary>
    internal static StarCatalog FromSections(
        uint nside,
        uint nLat,
        uint nLon,
        SectionView<long> ids,
        SectionView<float> ra,
        SectionView<float> dec,
        SectionView<float> mag,
        SectionView<uint> cellOffsets,
        SectionView<uint> starIndices,
        object? owner)
    {
        if (ra.Length != ids.Length || dec.Length != ids.Length || mag.Length != ids.Length)
        {
            throw Tetra3Exception.InvalidInput("StarCatalog: star sections have different lengths");
        }
        return new StarCatalog(nside, nLat, nLon, ids, ra, dec, mag, cellOffsets, starIndices, owner);
    }

    /// <summary>True for a catalog over T3M sections (<see cref="FromSections"/>).</summary>
    internal bool IsSectionBacked => _soa;

    /// <summary>What keeps a section-backed catalog's memory alive (the mapped file); null otherwise.</summary>
    internal object? Owner => _owner;

    /// <summary>Star <paramref name="i"/>, in storage order.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public CatalogStar GetStar(int i) =>
        _stars is not null ? _stars[i] : new CatalogStar(_ids.Span[i], _ra.Span[i], _dec.Span[i], _mag.Span[i]);

    /// <summary>The index resolution parameter.</summary>
    public uint Nside => _nside;

    /// <summary>Number of latitude bins (<c>3 * nside</c>).</summary>
    internal uint NLat => _nLat;

    /// <summary>Number of longitude bins (<c>4 * nside</c>).</summary>
    internal uint NLon => _nLon;

    /// <summary>The total number of stars in the catalog (Rust <c>len</c>).</summary>
    public int Count => _count;

    /// <summary><c>true</c> when the catalog contains no stars.</summary>
    public bool IsEmpty => _count == 0;

    /// <summary>
    /// All catalog stars, in storage order. A section-backed catalog builds this array on first use
    /// and keeps it (cold data: diagnostics, export, tests); use <see cref="GetStar"/> there instead.
    /// </summary>
    public ReadOnlySpan<CatalogStar> Stars
    {
        get
        {
            if (_stars is not null) return _stars;
            if (_starsCache is null)
            {
                var all = new CatalogStar[_count];
                for (int i = 0; i < all.Length; i++) all[i] = GetStar(i);
                _starsCache = all;
            }
            return _starsCache;
        }
    }

    /// <summary>Star ids, storage order (section-backed catalogs only; empty otherwise).</summary>
    internal ReadOnlySpan<long> IdSection => _ids.Span;

    /// <summary>CSR cell offsets (<c>12 * nside² + 1</c> entries).</summary>
    internal ReadOnlySpan<uint> CellOffsets => _cellOffsets.Span;

    /// <summary>CSR star indices, grouped by cell.</summary>
    internal ReadOnlySpan<uint> StarIndices => _starIndices.Span;

    /// <summary>
    /// Checks the spatial-index invariants that the constructor establishes but that
    /// deserialization can bypass. Every cone query indexes the CSR arrays and the star table with
    /// values derived from these fields, so a catalog decoded from a corrupt or tampered file must
    /// pass this check before use.
    /// </summary>
    /// <exception cref="Tetra3Exception">Kind <see cref="Tetra3ErrorKind.InvalidInput"/>.</exception>
    public void Validate()
    {
        if (_nside == 0 || _nside > MaxNside)
        {
            throw Tetra3Exception.InvalidInput($"StarCatalog: nside must be in [1, {MaxNside}], got {_nside}");
        }
        if (_nLat != 3 * _nside || _nLon != 4 * _nside)
        {
            throw Tetra3Exception.InvalidInput(
                $"StarCatalog: n_lat/n_lon ({_nLat}/{_nLon}) inconsistent with nside {_nside}");
        }
        long nCells = (long)_nLat * _nLon;
        ReadOnlySpan<uint> cellOffsets = _cellOffsets.Span;
        ReadOnlySpan<uint> starIndices = _starIndices.Span;
        if (cellOffsets.Length != nCells + 1)
        {
            throw Tetra3Exception.InvalidInput(
                $"StarCatalog: cell_offsets has {cellOffsets.Length} entries, expected {nCells + 1} (12*nside²+1)");
        }
        bool monotonic = cellOffsets[0] == 0;
        for (int i = 1; monotonic && i < cellOffsets.Length; i++)
        {
            if (cellOffsets[i - 1] > cellOffsets[i]) monotonic = false;
        }
        if (!monotonic || cellOffsets[(int)nCells] != (ulong)starIndices.Length)
        {
            throw Tetra3Exception.InvalidInput(
                "StarCatalog: cell_offsets must rise monotonically from 0 to star_indices.len()");
        }
        int nStars = _count;
        if (starIndices.Length != nStars)
        {
            throw Tetra3Exception.InvalidInput(
                $"StarCatalog: star_indices has {starIndices.Length} entries for {nStars} stars");
        }
        foreach (uint i in starIndices)
        {
            if (i >= (uint)nStars)
            {
                throw Tetra3Exception.InvalidInput("StarCatalog: star_indices contains an index past the star table");
            }
        }
    }

    /// <summary>
    /// <c>query_indices</c>: stars within <paramref name="radiusRad"/> of (RA, Dec), all radians.
    /// Clears <paramref name="output"/> and fills it with ascending, unique indices into
    /// <see cref="Stars"/>. Returns the count.
    /// </summary>
    public int QueryIndices(float raRad, float decRad, float radiusRad, StarIndexBuffer output)
    {
        Vec3f dir = StarCatalogMath.RadecToUvec(raRad, decRad);
        return QueryIndicesFromUvec(dir, radiusRad, output);
    }

    /// <summary>
    /// <c>query_indices_from_uvec</c>: stars around a (possibly non-unit) direction.
    /// <paramref name="dir"/> is normalized internally; <paramref name="radiusRad"/> is clamped to
    /// [0, π]. Each candidate's unit vector is recomputed from its (RA, Dec).
    /// </summary>
    public int QueryIndicesFromUvec(Vec3f dir, float radiusRad, StarIndexBuffer output) =>
        QueryUncached(dir, radiusRad, output);

    /// <summary>
    /// <c>query_indices_from_uvec_cached</c>: as <see cref="QueryIndicesFromUvec"/>, but reads each
    /// candidate's unit vector from <paramref name="unitVectors"/>, which MUST be index-aligned with
    /// <see cref="Stars"/>. The result is then identical, without the per-star trigonometry.
    /// </summary>
    internal int QueryIndicesFromUvecCached(Vec3f dir, float radiusRad, ReadOnlySpan<Vec3f> unitVectors, StarIndexBuffer output)
    {
        Debug.Assert(unitVectors.Length == _count, "unit_vectors cache must be index-aligned with stars");
        var src = new CandidateSource(this, CandidateMode.CachedVectors) { Vectors = unitVectors };
        return QueryImpl(dir, radiusRad, ref src, output);
    }

    /// <summary>
    /// <see cref="QueryIndicesFromUvecCached(Vec3f, float, ReadOnlySpan{Vec3f}, StarIndexBuffer)"/>
    /// with the unit vectors as structure-of-arrays (the T3M <c>StarX/Y/Z</c> sections), each
    /// index-aligned with <see cref="Stars"/>. Our own overload: the dot product is formed exactly as
    /// <see cref="Vec3f.Dot"/> forms it, so the result is identical.
    /// </summary>
    internal int QueryIndicesFromUvecCached(
        Vec3f dir,
        float radiusRad,
        ReadOnlySpan<float> x,
        ReadOnlySpan<float> y,
        ReadOnlySpan<float> z,
        StarIndexBuffer output)
    {
        Debug.Assert(x.Length == _count && y.Length == _count && z.Length == _count, "unit_vectors cache must be index-aligned with stars");
        var src = new CandidateSource(this, CandidateMode.CachedSoA) { X = x, Y = y, Z = z };
        return QueryImpl(dir, radiusRad, ref src, output);
    }

    private int QueryUncached(Vec3f dir, float radiusRad, StarIndexBuffer output)
    {
        var src = new CandidateSource(this, _soa ? CandidateMode.RadecSoA : CandidateMode.Stars);
        return QueryImpl(dir, radiusRad, ref src, output);
    }

    private enum CandidateMode
    {
        Stars,
        RadecSoA,
        CachedVectors,
        CachedSoA,
    }

    /// <summary>Where a query reads candidate unit vectors from, fetched once per query.</summary>
    private ref struct CandidateSource
    {
        public CandidateSource(StarCatalog catalog, CandidateMode mode)
        {
            Mode = mode;
            CellOffsets = catalog._cellOffsets.Span;
            StarIndices = catalog._starIndices.Span;
            Stars = catalog._stars;
            Ra = catalog._ra.Span;
            Dec = catalog._dec.Span;
        }

        public readonly CandidateMode Mode;
        public readonly ReadOnlySpan<uint> CellOffsets;
        public readonly ReadOnlySpan<uint> StarIndices;
        public readonly ReadOnlySpan<CatalogStar> Stars;
        public readonly ReadOnlySpan<float> Ra;
        public readonly ReadOnlySpan<float> Dec;
        public ReadOnlySpan<Vec3f> Vectors;
        public ReadOnlySpan<float> X;
        public ReadOnlySpan<float> Y;
        public ReadOnlySpan<float> Z;
    }

    private int QueryImpl(Vec3f dir, float radiusRad, ref CandidateSource src, StarIndexBuffer output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Clear();
        if (IsEmpty) return 0;

        float radius = Math.Clamp(radiusRad, 0f, Pi);
        dir = NormalizeOrFallback(dir);
        float cosRadius = MathF.Cos(radius);

        float zStep = 2f / (float)_nLat;
        float lonStep = Tau / (float)_nLon;

        // A cone of radius ≥ 90° reaches past the equator of the sphere it is centered on; the
        // declination band below is only a valid bound below that, so scan everything.
        if (radius >= FracPi2)
        {
            for (uint latBin = 0; latBin < _nLat; latBin++)
            {
                for (uint lonBin = 0; lonBin < _nLon; lonBin++)
                {
                    CollectCellMatches(ref src, latBin, lonBin, dir, cosRadius, output);
                }
            }
            output.SortAndDedup();
            return output.Count;
        }

        float zCenter = Math.Clamp(dir.Z, -1f, 1f);
        float decCenter = MathF.Asin(zCenter);
        // Exact declination band of the cone, [δc − r, δc + r] clamped to the poles.
        float zMin = MathF.Sin(RustMath.Max(decCenter - radius, -FracPi2));
        float zMax = MathF.Sin(RustMath.Min(decCenter + radius, FracPi2));

        float phi = MathF.Atan2(dir.Y, dir.X);
        if (phi < 0f)
        {
            phi += Tau;
        }

        uint latStart = ZToLatBin(_nLat, zMin);
        uint latEnd = ZToLatBin(_nLat, zMax);
        for (uint latBin = latStart; latBin <= latEnd; latBin++)
        {
            // Exact RA half-width of the cone over this bin's declination range (plus one RA bin of
            // quantization slack). A cone that wraps a pole is π wide at every declination between
            // the pole and its far edge, including bins that do not touch the pole.
            float decLo = MathF.Asin(Math.Clamp(-1f + ((float)latBin * zStep), -1f, 1f));
            float decHi = MathF.Asin(Math.Clamp(-1f + ((float)(latBin + 1) * zStep), -1f, 1f));
            float lonHalfSpan = ConeRaHalfSpan(decLo, decHi, decCenter, radius) + lonStep;

            float lonMin = phi - lonHalfSpan;
            float lonMax = phi + lonHalfSpan;

            if (lonMax - lonMin >= Tau)
            {
                for (uint lonBin = 0; lonBin < _nLon; lonBin++)
                {
                    CollectCellMatches(ref src, latBin, lonBin, dir, cosRadius, output);
                }
                continue;
            }

            // for_each_wrapped_lon_bin, inlined (a closure would allocate).
            float start = WrapAngle(lonMin);
            float end = WrapAngle(lonMax);
            uint startBin = PhiToLonBin(_nLon, start);
            uint endBin = PhiToLonBin(_nLon, end);

            // The range wraps through 0 exactly when the wrapped start *angle* lies past the
            // wrapped end angle (compare angles, not bins).
            if (start <= end)
            {
                for (uint lonBin = startBin; lonBin <= endBin; lonBin++)
                {
                    CollectCellMatches(ref src, latBin, lonBin, dir, cosRadius, output);
                }
                continue;
            }

            for (uint lonBin = startBin; lonBin < _nLon; lonBin++)
            {
                CollectCellMatches(ref src, latBin, lonBin, dir, cosRadius, output);
            }
            for (uint lonBin = 0; lonBin <= endBin; lonBin++)
            {
                CollectCellMatches(ref src, latBin, lonBin, dir, cosRadius, output);
            }
        }

        output.SortAndDedup();
        return output.Count;
    }

    private void CollectCellMatches(
        ref CandidateSource src,
        uint latBin,
        uint lonBin,
        Vec3f dir,
        float cosRadius,
        StarIndexBuffer output)
    {
        int cell = (int)((latBin * _nLon) + lonBin);
        int start = (int)src.CellOffsets[cell];
        int end = (int)src.CellOffsets[cell + 1];
        ReadOnlySpan<uint> indices = src.StarIndices;

        // One loop per source, so the mode test stays out of the per-star loop. Every branch forms
        // the same unit vector and the same `Vec3f.Dot`.
        switch (src.Mode)
        {
            case CandidateMode.CachedVectors:
                for (int flat = start; flat < end; flat++)
                {
                    int starIdx = (int)indices[flat];
                    if (dir.Dot(src.Vectors[starIdx]) >= cosRadius) output.Add(starIdx);
                }
                break;
            case CandidateMode.CachedSoA:
                for (int flat = start; flat < end; flat++)
                {
                    int starIdx = (int)indices[flat];
                    if (dir.Dot(new Vec3f(src.X[starIdx], src.Y[starIdx], src.Z[starIdx])) >= cosRadius) output.Add(starIdx);
                }
                break;
            case CandidateMode.RadecSoA:
                for (int flat = start; flat < end; flat++)
                {
                    int starIdx = (int)indices[flat];
                    if (dir.Dot(StarCatalogMath.RadecToUvec(src.Ra[starIdx], src.Dec[starIdx])) >= cosRadius) output.Add(starIdx);
                }
                break;
            default:
                for (int flat = start; flat < end; flat++)
                {
                    int starIdx = (int)indices[flat];
                    if (dir.Dot(src.Stars[starIdx].UVec()) >= cosRadius) output.Add(starIdx);
                }
                break;
        }
    }

    internal static uint CellForRadec(uint nLat, uint nLon, float raRad, float decRad)
    {
        float phi = WrapAngle(raRad);
        if (phi >= Tau)
        {
            phi = 0f;
        }
        float z = Math.Clamp(MathF.Sin(decRad), -1f, 1f);
        uint latBin = ZToLatBin(nLat, z);
        uint lonBin = PhiToLonBin(nLon, phi);
        return (latBin * nLon) + lonBin;
    }

    internal static uint ZToLatBin(uint nLat, float z)
    {
        float u = Math.Clamp((Math.Clamp(z, -1f, 1f) + 1f) * 0.5f, 0f, 1f);
        uint idx = RustMath.ToU32Sat(MathF.Floor(u * (float)nLat));
        if (idx >= nLat)
        {
            idx = nLat - 1;
        }
        return idx;
    }

    internal static uint PhiToLonBin(uint nLon, float phi)
    {
        float u = Math.Clamp(phi / Tau, 0f, 1f - RustMath.F32Epsilon);
        uint idx = RustMath.ToU32Sat(MathF.Floor(u * (float)nLon));
        if (idx >= nLon)
        {
            idx = nLon - 1;
        }
        return idx;
    }

    /// <summary>
    /// <c>cone_width_at_dec</c>: half-width in RA of a cone (center declination
    /// <paramref name="decC"/>, radius <paramref name="r"/> &lt; 90°) along the parallel at
    /// <paramref name="dec"/>, from <c>cos r = sin δc sin δ + cos δc cos δ cos Δα</c>. 0 when the
    /// parallel misses the cone, π when the cone wraps the whole parallel.
    /// </summary>
    internal static float ConeWidthAtDec(float dec, float decC, float r)
    {
        float num = MathF.Cos(r) - (MathF.Sin(decC) * MathF.Sin(dec));
        float den = MathF.Cos(decC) * MathF.Cos(dec);
        if (den <= 1e-12f)
        {
            // At a pole: inside iff the pole is within r of the center.
            return num <= 0f ? Pi : 0f;
        }
        float c = num / den;
        if (c >= 1f)
        {
            return 0f;
        }
        if (c <= -1f)
        {
            return Pi;
        }
        return MathF.Acos(c);
    }

    /// <summary>
    /// <c>cone_ra_half_span</c>: largest RA half-width of the cone over the declination band
    /// [<paramref name="decLo"/>, <paramref name="decHi"/>]. The width is unimodal in declination,
    /// peaking at the tangent declination <c>sin δ* = sin δc / cos r</c> (when it exists), so the
    /// band maximum is at an edge or at δ* clamped into the band.
    /// </summary>
    internal static float ConeRaHalfSpan(float decLo, float decHi, float decC, float r)
    {
        float span = RustMath.Max(ConeWidthAtDec(decLo, decC, r), ConeWidthAtDec(decHi, decC, r));
        float cosR = MathF.Cos(r);
        if (cosR > 0f)
        {
            float s = MathF.Sin(decC) / cosR;
            if (MathF.Abs(s) <= 1f)
            {
                float decStar = Math.Clamp(MathF.Asin(s), decLo, decHi);
                span = RustMath.Max(span, ConeWidthAtDec(decStar, decC, r));
            }
        }
        return RustMath.Min(span, Pi);
    }

    /// <summary>
    /// Our own addition (not in tetra3): an upper bound on the indices a cone query of radius
    /// <paramref name="radiusRad"/> adds to its output before the dedup, for any center. It is the
    /// most crowded run of declination bins a cone can span, each bin counted at its most crowded
    /// run of longitude bins as wide as the cone can be there (whole rings near a pole, plus the one
    /// cell a nearly full wrapped range visits twice). Cell-granular, so loose; callers size query
    /// buffers with it before a solve so that no query has to grow them. O(cells), no allocation.
    /// </summary>
    internal int ConeCapacityBound(double radiusRad)
    {
        if (IsEmpty) return 0;
        double r = Math.Clamp(radiusRad, 0.0, Math.PI);
        // A cone of 90° or more is a full scan, which visits every cell once.
        if (!(r < (Math.PI / 2.0) - 1e-6)) return _count;

        ReadOnlySpan<uint> offsets = _cellOffsets.Span;
        int nLat = (int)_nLat;
        int nLon = (int)_nLon;
        double zStep = 2.0 / nLat;
        double lonStep = Math.Tau / nLon;
        // The cone's z extent is at most 2 sin r, so it spans at most this many bins (+1 for rounding).
        int rings = Math.Min(nLat, (int)Math.Floor(2.0 * Math.Sin(r) / zStep) + 3);
        long window = 0;
        long best = 0;
        for (int lat = 0; lat < nLat; lat++)
        {
            window += RingCapacityBound(offsets, lat, nLat, nLon, zStep, lonStep, r);
            if (lat >= rings) window -= RingCapacityBound(offsets, lat - rings, nLat, nLon, zStep, lonStep, r);
            best = Math.Max(best, window);
        }
        return (int)Math.Min(best, int.MaxValue);
    }

    private static long RingCapacityBound(ReadOnlySpan<uint> offsets, int lat, int nLat, int nLon, double zStep, double lonStep, double r)
    {
        double decLo = Math.Asin(Math.Clamp(-1.0 + (lat * zStep), -1.0, 1.0));
        double decHi = Math.Asin(Math.Clamp(-1.0 + ((lat + 1) * zStep), -1.0, 1.0));
        double decMax = Math.Max(Math.Abs(decLo), Math.Abs(decHi));
        int first = lat * nLon;

        // RA half-width of a cone at declination δ: cos δ · sin Δα ≤ sin r (distance to the
        // center's meridian). A cone whose center lies within 2r of a pole can wrap past it, so
        // rings within 3r of a pole count whole. The query adds one RA bin each side.
        int bins = nLon;
        if (decMax + (3.0 * r) < (Math.PI / 2.0) - 1e-6)
        {
            double s = Math.Sin(r) / Math.Cos(decMax);
            if (s < 1.0)
            {
                double halfSpan = Math.Asin(s) + 1e-3 + lonStep;
                bins = Math.Min(nLon, (int)Math.Floor(2.0 * halfSpan / lonStep) + 2);
            }
        }

        if (bins >= nLon - 1)
        {
            long total = offsets[first + nLon] - offsets[first];
            uint maxCell = 0;
            for (int lon = 0; lon < nLon; lon++) maxCell = Math.Max(maxCell, offsets[first + lon + 1] - offsets[first + lon]);
            return total + maxCell;
        }

        // Most crowded run of `bins` consecutive longitude bins (wrapping).
        long run = 0;
        for (int lon = 0; lon < bins; lon++) run += offsets[first + lon + 1] - offsets[first + lon];
        long most = run;
        for (int start = 1; start < nLon; start++)
        {
            int add = (start + bins - 1) % nLon;
            int drop = start - 1;
            run += (long)(offsets[first + add + 1] - offsets[first + add]) - (offsets[first + drop + 1] - offsets[first + drop]);
            most = Math.Max(most, run);
        }
        return most;
    }

    private static float WrapAngle(float thetaRad) => RustMath.RemEuclid(thetaRad, Tau);

    /// <summary><c>normalize_or_fallback</c>: per-component division by the norm (not a reciprocal multiply).</summary>
    private static Vec3f NormalizeOrFallback(Vec3f v)
    {
        float n = v.Norm();
        return n > 0f ? v / n : new Vec3f(1f, 0f, 0f);
    }
}
