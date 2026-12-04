using System.Buffers.Binary;
using Tetra3Sharp.Format;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Tests.Solver;

/// <summary>
/// Test-only encoder for format 1: the <c>#[cfg_attr(test, derive(Serialize))]</c> of
/// <c>SolverDatabaseV1</c> (the current fields, but the pattern table as
/// <c>PatternCatalogV1 { entries: Vec&lt;PatternEntry&gt; }</c>, a dense postcard sequence with each
/// entry's <c>_pad</c>). The library only reads format 1.
/// </summary>
internal static class LegacyDatabaseWriter
{
    /// <summary><c>postcard::to_allocvec(&amp;SolverDatabaseV1 { .. })</c>: the bare (pre-0.13) payload.</summary>
    public static byte[] V1Payload(SolverDatabase db, ushort pad = 0)
    {
        var w = new PostcardWriter();

        // star_catalog
        w.WriteUInt32(db.StarCatalog.Nside);
        w.WriteUInt32(db.StarCatalog.NLat);
        w.WriteUInt32(db.StarCatalog.NLon);
        ReadOnlySpan<CatalogStar> stars = db.StarCatalog.Stars;
        w.WriteLength(stars.Length);
        foreach (CatalogStar s in stars)
        {
            w.WriteInt64(s.Id);
            w.WriteSingle(s.RaRad);
            w.WriteSingle(s.DecRad);
            w.WriteSingle(s.Mag);
        }
        WriteUInt32Array(w, db.StarCatalog.CellOffsets);
        WriteUInt32Array(w, db.StarCatalog.StarIndices);

        // star_vectors
        w.WriteLength(db.StarVectors.Length);
        foreach (var v in db.StarVectors)
        {
            w.WriteSingle(v.X);
            w.WriteSingle(v.Y);
            w.WriteSingle(v.Z);
        }

        // star_catalog_ids
        w.WriteLength(db.StarCatalogIds.Length);
        foreach (long id in db.StarCatalogIds) w.WriteInt64(id);

        // pattern_catalog: PatternCatalogV1 { entries: db.pattern_catalog.to_dense() }
        PatternEntry[] dense = db.PatternCatalog.ToDense();
        w.WriteLength(dense.Length);
        foreach (PatternEntry e in dense)
        {
            foreach (uint i in e.StarIndices) w.WriteUInt32(i);
            w.WriteSingle(e.LargestEdge);
            w.WriteUInt16(e.KeyHash);
            w.WriteUInt16(pad);
        }

        // props
        DatabaseProperties p = db.Props;
        w.WriteUInt32(p.PatternBins);
        w.WriteSingle(p.PatternMaxError);
        w.WriteSingle(p.MaxFovRad);
        w.WriteSingle(p.MinFovRad);
        w.WriteSingle(p.StarMaxMagnitude);
        w.WriteUInt32(p.NumPatterns);
        w.WriteUInt16(p.EpochEquinox);
        w.WriteSingle(p.EpochProperMotionYear);
        w.WriteUInt32(p.VerificationStarsPerFov);
        w.WriteUInt32(p.LatticeFieldOversampling);
        w.WriteUInt32(p.PatternsPerLatticeField);
        return w.ToArray();
    }

    /// <summary>The 0.13 file: <c>"T3DB"</c>, version <paramref name="version"/> (LE u16), then <paramref name="payload"/>.</summary>
    public static byte[] WithHeader(ReadOnlySpan<byte> payload, ushort version = 1)
    {
        byte[] bytes = new byte[6 + payload.Length];
        "T3DB"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), version);
        payload.CopyTo(bytes.AsSpan(6));
        return bytes;
    }

    private static void WriteUInt32Array(PostcardWriter w, ReadOnlySpan<uint> values)
    {
        w.WriteLength(values.Length);
        foreach (uint v in values) w.WriteUInt32(v);
    }
}
