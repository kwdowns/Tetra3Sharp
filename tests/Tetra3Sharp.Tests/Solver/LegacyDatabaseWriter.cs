// Ported to C# from tetra3 0.14.0 (src/solver/database.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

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
        w.WriteU32(db.StarCatalog.Nside);
        w.WriteU32(db.StarCatalog.NLat);
        w.WriteU32(db.StarCatalog.NLon);
        ReadOnlySpan<CatalogStar> stars = db.StarCatalog.Stars;
        w.WriteUsize(stars.Length);
        foreach (CatalogStar s in stars)
        {
            w.WriteI64(s.Id);
            w.WriteF32(s.RaRad);
            w.WriteF32(s.DecRad);
            w.WriteF32(s.Mag);
        }
        WriteU32s(w, db.StarCatalog.CellOffsets);
        WriteU32s(w, db.StarCatalog.StarIndices);

        // star_vectors
        w.WriteUsize(db.StarVectors.Length);
        foreach (var v in db.StarVectors)
        {
            w.WriteF32(v.X);
            w.WriteF32(v.Y);
            w.WriteF32(v.Z);
        }

        // star_catalog_ids
        w.WriteUsize(db.StarCatalogIds.Length);
        foreach (long id in db.StarCatalogIds) w.WriteI64(id);

        // pattern_catalog: PatternCatalogV1 { entries: db.pattern_catalog.to_dense() }
        PatternEntry[] dense = db.PatternCatalog.ToDense();
        w.WriteUsize(dense.Length);
        foreach (PatternEntry e in dense)
        {
            foreach (uint i in e.StarIndices) w.WriteU32(i);
            w.WriteF32(e.LargestEdge);
            w.WriteU16(e.KeyHash);
            w.WriteU16(pad);
        }

        // props
        DatabaseProperties p = db.Props;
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

    private static void WriteU32s(PostcardWriter w, ReadOnlySpan<uint> values)
    {
        w.WriteUsize(values.Length);
        foreach (uint v in values) w.WriteU32(v);
    }
}
