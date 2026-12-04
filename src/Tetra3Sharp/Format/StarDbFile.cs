using System.Buffers.Binary;
using System.IO.MemoryMappedFiles;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Tetra3Sharp.LinearAlgebra;
using Tetra3Sharp.Solver;

namespace Tetra3Sharp.Format;

/// <summary>
/// T3M v1, the memory-mapped star-database format (not part of tetra3): a little-endian file of 64-byte-aligned
/// sections that are mapped and read in place, with no parsing and no copy. The T3DB v2 codec
/// (<see cref="SolverDatabase.ToBytes"/>) is the format tetra3rs reads and writes.
/// </summary>
/// <remarks>
/// <para>Header (192 bytes), then the section table (13 entries of 24 bytes), then the sections:</para>
/// <code>
///   0  "T3MD"           4  u32 version (1)      8  u32 flags (0)       12 u32 header bytes (192)
///  16  u64 file length  24  sha256 of the source catalog (32 bytes)
///  56  u32 n_stars      60  u32 nside           64  u32 n_lat          68 u32 n_lon
///  72  u64 n_slots      80  u32 max star index (u32::MAX without patterns)  84 u32 section count (13)
///  88  DatabaseProperties: u32 pattern_bins, f32 pattern_max_error, f32 max_fov_rad, f32 min_fov_rad,
///      f32 star_max_magnitude, u32 num_patterns, u16 epoch_equinox, u16 zero, f32 epoch_proper_motion_year,
///      u32 verification_stars_per_fov, u32 lattice_field_oversampling, u32 patterns_per_lattice_field
/// 132  u8 length + 31 bytes: tetra3 version (ASCII, zero padded)     164..192 zero
/// 192  section table: (u32 id, u32 element size, u64 offset, u64 count) × 13
/// </code>
/// <para>
/// The writer is deterministic (every gap is zero, no timestamp). The loader checks the magic,
/// version, flags, length, every section's id, element size, bounds, alignment and overlap, the count
/// relations between sections, <c>num_patterns ≤ n_slots</c>, <c>max_star_index &lt; n_stars</c>, the
/// whole rank directory (each block's prefix count, no bit past <c>n_slots</c>, the last block's
/// popcount), the grid (<see cref="StarCatalog.Validate"/>) and the properties
/// (<see cref="SolverDatabase.Validate()"/>), and scans every pattern entry: each star index must be
/// below <c>n_stars</c> and the largest must equal the stored one, as tetra3's validate requires.
/// </para>
/// </remarks>
internal static unsafe partial class StarDbFile
{
    /// <summary>Format version this build reads and writes.</summary>
    public const uint FormatVersion = 1;

    /// <summary>The tetra3 release this library ports.</summary>
    public const string PortedTetra3Version = "0.14.0";

    internal const int HeaderBytes = 192;
    internal const int SectionEntryBytes = 24;
    internal const int SectionCount = 13;
    internal const int SectionAlignment = 64;
    internal const int Tetra3VersionMaxBytes = 31;

    /// <summary>Byte offset of the first section in a file this writer produces.</summary>
    internal const int FirstSectionOffset = 512;

    internal static ReadOnlySpan<byte> Magic => "T3MD"u8;

    // Header field offsets.
    internal const int OffVersion = 4;
    internal const int OffFlags = 8;
    internal const int OffHeaderBytes = 12;
    internal const int OffFileLength = 16;
    internal const int OffSha256 = 24;
    internal const int OffNumStars = 56;
    internal const int OffNside = 60;
    internal const int OffNLat = 64;
    internal const int OffNLon = 68;
    internal const int OffNumSlots = 72;
    internal const int OffMaxStarIndex = 80;
    internal const int OffSectionCount = 84;
    internal const int OffProps = 88;
    internal const int OffNumPatterns = OffProps + 20;
    internal const int OffEquinoxPad = OffProps + 26;
    internal const int OffTetra3Version = 132;
    internal const int OffReserved = 164;

    // Layout order of the sections in a written file: the pattern table first (probe order), then
    // the hot star vectors and grid, then the cold star fields.
    private static readonly MappedSection[] LayoutOrder =
    [
        MappedSection.PatternRank, MappedSection.PatKeyHash, MappedSection.PatStars, MappedSection.PatLargestEdge,
        MappedSection.StarX, MappedSection.StarY, MappedSection.StarZ,
        MappedSection.CellOffsets, MappedSection.CellStars,
        MappedSection.StarId, MappedSection.StarMag, MappedSection.StarRa, MappedSection.StarDec,
    ];

    /// <summary>Element size in bytes of each section id.</summary>
    internal static uint ElementSize(MappedSection id) => id switch
    {
        MappedSection.StarId => 8,
        MappedSection.PatternRank => 64,
        MappedSection.PatKeyHash => 2,
        MappedSection.PatStars => 16,
        MappedSection.StarX or MappedSection.StarY or MappedSection.StarZ or MappedSection.StarMag
            or MappedSection.StarRa or MappedSection.StarDec or MappedSection.CellOffsets
            or MappedSection.CellStars or MappedSection.PatLargestEdge => 4,
        _ => 0,
    };

    // ── Writer ──

    /// <summary>
    /// Encode <paramref name="db"/> as T3M v1. The database is validated first; its
    /// <see cref="SolverDatabase.StarCatalogIds"/> must equal the catalog's star ids (true of every
    /// generated or imported database), because the file stores the ids once.
    /// </summary>
    public static byte[] ToBytes(SolverDatabase db, MappedBuildInfo info)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(info);
        RequireLittleEndian();
        db.Validate();

        if (info.SourceSha256 is null || info.SourceSha256.Length != 32)
        {
            throw new ArgumentException("SourceSha256 must be 32 bytes", nameof(info));
        }
        byte[] version = Encoding.ASCII.GetBytes(info.Tetra3Version ?? "");
        if (version.Length > Tetra3VersionMaxBytes)
        {
            throw new ArgumentException($"Tetra3Version is longer than {Tetra3VersionMaxBytes} bytes", nameof(info));
        }

        StarCatalog cat = db.StarCatalog;
        PatternCatalog pc = db.PatternCatalog;
        int nStars = cat.Count;
        int nPatterns = pc.NumOccupied;
        ReadOnlySpan<long> ids = db.StarCatalogIds;
        for (int i = 0; i < nStars; i++)
        {
            if (ids[i] != cat.GetStar(i).Id)
            {
                throw Tetra3Exception.InvalidInput(
                    $"T3M: star_catalog_ids[{i}] ({ids[i]}) differs from the catalog's star id ({cat.GetStar(i).Id}); the format stores ids once");
            }
        }

        // Section counts and layout.
        Span<long> counts = stackalloc long[SectionCount + 1];
        counts[(int)MappedSection.StarX] = nStars;
        counts[(int)MappedSection.StarY] = nStars;
        counts[(int)MappedSection.StarZ] = nStars;
        counts[(int)MappedSection.StarId] = nStars;
        counts[(int)MappedSection.StarMag] = nStars;
        counts[(int)MappedSection.StarRa] = nStars;
        counts[(int)MappedSection.StarDec] = nStars;
        counts[(int)MappedSection.CellOffsets] = cat.CellOffsets.Length;
        counts[(int)MappedSection.CellStars] = cat.StarIndices.Length;
        counts[(int)MappedSection.PatternRank] = pc.Blocks.Length;
        counts[(int)MappedSection.PatKeyHash] = nPatterns;
        counts[(int)MappedSection.PatStars] = nPatterns;
        counts[(int)MappedSection.PatLargestEdge] = nPatterns;

        Span<long> offsets = stackalloc long[SectionCount + 1];
        long pos = FirstSectionOffset;
        foreach (MappedSection id in LayoutOrder)
        {
            offsets[(int)id] = pos;
            pos = AlignUp(pos + (counts[(int)id] * ElementSize(id)), SectionAlignment);
        }
        // The file ends where the last section ends (no trailing pad).
        MappedSection last = LayoutOrder[^1];
        long fileLength = offsets[(int)last] + (counts[(int)last] * ElementSize(last));
        if (fileLength > Array.MaxLength)
        {
            throw Tetra3Exception.InvalidInput($"T3M: {fileLength} bytes do not fit in one buffer");
        }

        byte[] file = new byte[fileLength];
        Span<byte> f = file;

        // Header.
        Magic.CopyTo(f);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffVersion..], FormatVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffFlags..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffHeaderBytes..], HeaderBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(f[OffFileLength..], (ulong)fileLength);
        info.SourceSha256.CopyTo(f[OffSha256..]);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffNumStars..], (uint)nStars);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffNside..], cat.Nside);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffNLat..], cat.NLat);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffNLon..], cat.NLon);
        BinaryPrimitives.WriteUInt64LittleEndian(f[OffNumSlots..], (ulong)pc.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffMaxStarIndex..], pc.MaxStarIndex() ?? uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(f[OffSectionCount..], SectionCount);
        WriteProps(f[OffProps..], db.Props);
        f[OffTetra3Version] = (byte)version.Length;
        version.CopyTo(f[(OffTetra3Version + 1)..]);

        // Section table, in id order.
        for (int k = 0; k < SectionCount; k++)
        {
            var id = (MappedSection)(k + 1);
            Span<byte> e = f.Slice(HeaderBytes + (k * SectionEntryBytes), SectionEntryBytes);
            BinaryPrimitives.WriteUInt32LittleEndian(e, (uint)id);
            BinaryPrimitives.WriteUInt32LittleEndian(e[4..], ElementSize(id));
            BinaryPrimitives.WriteUInt64LittleEndian(e[8..], (ulong)offsets[(int)id]);
            BinaryPrimitives.WriteUInt64LittleEndian(e[16..], (ulong)counts[(int)id]);
        }

        // Sections.
        ReadOnlySpan<Float3> vectors = db.StarVectors;
        Span<float> x = Section<float>(f, offsets, counts, MappedSection.StarX);
        Span<float> y = Section<float>(f, offsets, counts, MappedSection.StarY);
        Span<float> z = Section<float>(f, offsets, counts, MappedSection.StarZ);
        Span<long> idOut = Section<long>(f, offsets, counts, MappedSection.StarId);
        Span<float> mag = Section<float>(f, offsets, counts, MappedSection.StarMag);
        Span<float> ra = Section<float>(f, offsets, counts, MappedSection.StarRa);
        Span<float> dec = Section<float>(f, offsets, counts, MappedSection.StarDec);
        for (int i = 0; i < nStars; i++)
        {
            x[i] = vectors[i].X;
            y[i] = vectors[i].Y;
            z[i] = vectors[i].Z;
            CatalogStar s = cat.GetStar(i);
            idOut[i] = s.Id;
            mag[i] = s.Mag;
            ra[i] = s.RaRad;
            dec[i] = s.DecRad;
        }
        cat.CellOffsets.CopyTo(Section<uint>(f, offsets, counts, MappedSection.CellOffsets));
        cat.StarIndices.CopyTo(Section<uint>(f, offsets, counts, MappedSection.CellStars));
        pc.Blocks.CopyTo(Section<RankBlock>(f, offsets, counts, MappedSection.PatternRank));
        pc.CopySoA(
            Section<ushort>(f, offsets, counts, MappedSection.PatKeyHash),
            MemoryMarshal.Cast<byte, uint>(SectionBytes(f, offsets, counts, MappedSection.PatStars)),
            Section<float>(f, offsets, counts, MappedSection.PatLargestEdge));
        return file;
    }

    /// <summary>Write <paramref name="db"/> to <paramref name="path"/> as T3M v1 (<see cref="ToBytes"/>).</summary>
    public static void Write(SolverDatabase db, string path, MappedBuildInfo info)
    {
        byte[] bytes = ToBytes(db, info);
        try
        {
            File.WriteAllBytes(path, bytes);
        }
        catch (IOException e)
        {
            throw Tetra3Exception.Io(e);
        }
    }

    // ── Loader ──

    /// <summary>
    /// Map a T3M file read-only and validate it. The returned database's star catalog and pattern
    /// table are views over the mapping; dispose the result to unmap (which invalidates them).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="workers">Threads for the pattern-index scan (1 = sequential).</param>
    /// <exception cref="Tetra3Exception">An I/O error, or a file that fails any check (kind InvalidInput).</exception>
    private static MappedStarDb OpenCore(string path, int workers)
    {
        ArgumentNullException.ThrowIfNull(path);
        RequireLittleEndian();
        FileStream? fs = null;
        MemoryMappedFile? mmf = null;
        MemoryMappedViewAccessor? view = null;
        bool acquired = false;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, FileOptions.None);
            long length = fs.Length;
            // CreateFromFile rejects an empty file; a file shorter than the header fails here first.
            if (length < HeaderBytes) throw Truncated(length);
            mmf = MemoryMappedFile.CreateFromFile(fs, null, 0, MemoryMappedFileAccess.Read, HandleInheritability.None, leaveOpen: false);
            fs = null; // owned by the mapping now
            view = mmf.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read);
            byte* p = null;
            view.SafeMemoryMappedViewHandle.AcquirePointer(ref p);
            acquired = true;
            p += view.PointerOffset;
            var owner = new MappedStarDb(mmf, view, null);
            owner.Attach(Parse(p, length, owner, workers));
            return owner;
        }
        catch (IOException e)
        {
            Cleanup();
            throw Tetra3Exception.Io(e);
        }
        catch
        {
            Cleanup();
            throw;
        }

        void Cleanup()
        {
            if (acquired) view!.SafeMemoryMappedViewHandle.ReleasePointer();
            view?.Dispose();
            mmf?.Dispose();
            fs?.Dispose();
        }
    }

    /// <summary>
    /// Load a T3M image from memory: the bytes are copied once into a pinned, 64-byte-aligned buffer
    /// that the database's views point into (<see cref="Open"/> maps a file instead).
    /// </summary>
    private static MappedStarDb LoadCore(ReadOnlySpan<byte> bytes, int workers)
    {
        RequireLittleEndian();
        if (bytes.Length < HeaderBytes) throw Truncated(bytes.Length);
        byte[] buffer = GC.AllocateUninitializedArray<byte>(bytes.Length + SectionAlignment, pinned: true);
        byte* basePtr = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(buffer));
        int shift = (int)((SectionAlignment - ((nint)basePtr & (SectionAlignment - 1))) & (SectionAlignment - 1));
        bytes.CopyTo(buffer.AsSpan(shift));
        var owner = new MappedStarDb(null, null, buffer);
        owner.Attach(Parse(basePtr + shift, bytes.Length, owner, workers));
        return owner;
    }

    /// <summary>Decode and check the header of a T3M file without the section checks (the tool's <c>info</c>).</summary>
    public static MappedDatabaseHeader ReadHeader(ReadOnlySpan<byte> bytes, long fileLength)
    {
        fixed (byte* p = bytes)
        {
            return ParseHeader(p, Math.Min(bytes.Length, fileLength), fileLength);
        }
    }

    private static MappedDatabaseHeader ParseHeader(byte* p, long available, long fileLength)
    {
        if (fileLength < HeaderBytes || available < HeaderBytes) throw Truncated(fileLength);
        var h = new ReadOnlySpan<byte>(p, HeaderBytes);
        if (!h.StartsWith(Magic)) throw Invalid("not a T3M file (bad magic)");
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(h[OffVersion..]);
        if (version != FormatVersion)
        {
            throw Invalid($"unsupported T3M version {version} (this build reads version {FormatVersion})");
        }
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(h[OffFlags..]);
        if (flags != 0) throw Invalid($"unsupported T3M flags 0x{flags:x8}");
        uint headerBytes = BinaryPrimitives.ReadUInt32LittleEndian(h[OffHeaderBytes..]);
        if (headerBytes != HeaderBytes) throw Invalid($"T3M header size {headerBytes}, expected {HeaderBytes}");
        ulong declared = BinaryPrimitives.ReadUInt64LittleEndian(h[OffFileLength..]);
        if (declared != (ulong)fileLength)
        {
            throw Invalid($"T3M file is {fileLength} bytes but its header says {declared} (truncated or extended)");
        }
        if (BinaryPrimitives.ReadUInt16LittleEndian(h[OffEquinoxPad..]) != 0 || h[OffReserved..].ContainsAnyExcept((byte)0))
        {
            throw Invalid("T3M header reserved bytes are not zero");
        }
        int vlen = h[OffTetra3Version];
        ReadOnlySpan<byte> vfield = h.Slice(OffTetra3Version + 1, Tetra3VersionMaxBytes);
        if (vlen > Tetra3VersionMaxBytes || vfield[vlen..].ContainsAnyExcept((byte)0))
        {
            throw Invalid("T3M tetra3 version field is malformed");
        }
        uint nStars = BinaryPrimitives.ReadUInt32LittleEndian(h[OffNumStars..]);
        ulong nSlots = BinaryPrimitives.ReadUInt64LittleEndian(h[OffNumSlots..]);
        if (nStars > int.MaxValue) throw Invalid($"T3M: {nStars} stars do not fit in memory");
        if (nSlots > int.MaxValue) throw Invalid($"T3M: pattern table of {nSlots} slots does not fit in memory");
        uint sectionCount = BinaryPrimitives.ReadUInt32LittleEndian(h[OffSectionCount..]);
        if (sectionCount != SectionCount) throw Invalid($"T3M section count {sectionCount}, expected {SectionCount}");
        long tableEnd = HeaderBytes + ((long)SectionCount * SectionEntryBytes);
        if (fileLength < tableEnd || available < tableEnd) throw Invalid("T3M section table runs past the end of the file");

        var sections = new (MappedSection Id, uint ElementSize, long Offset, long Count)[SectionCount];
        var table = new ReadOnlySpan<byte>(p + HeaderBytes, SectionCount * SectionEntryBytes);
        for (int k = 0; k < SectionCount; k++)
        {
            ReadOnlySpan<byte> e = table.Slice(k * SectionEntryBytes, SectionEntryBytes);
            uint id = BinaryPrimitives.ReadUInt32LittleEndian(e);
            uint elem = BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
            ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(e[8..]);
            ulong count = BinaryPrimitives.ReadUInt64LittleEndian(e[16..]);
            sections[k] = ((MappedSection)id, elem, offset > long.MaxValue ? -1 : (long)offset, count > long.MaxValue ? -1 : (long)count);
        }

        return new MappedDatabaseHeader
        {
            Version = version,
            Flags = flags,
            FileLength = fileLength,
            SourceSha256 = h.Slice(OffSha256, 32).ToArray(),
            Tetra3Version = Encoding.ASCII.GetString(vfield[..vlen]),
            NumStars = (int)nStars,
            Nside = BinaryPrimitives.ReadUInt32LittleEndian(h[OffNside..]),
            NLat = BinaryPrimitives.ReadUInt32LittleEndian(h[OffNLat..]),
            NLon = BinaryPrimitives.ReadUInt32LittleEndian(h[OffNLon..]),
            NumSlots = (int)nSlots,
            MaxStarIndex = BinaryPrimitives.ReadUInt32LittleEndian(h[OffMaxStarIndex..]),
            Props = ReadProps(h[OffProps..]),
            Sections = sections,
        };
    }

    private static SolverDatabase Parse(byte* p, long length, MappedStarDb owner, int workers)
    {
        MappedDatabaseHeader header = ParseHeader(p, length, length);
        owner.Header = header;
        long tableEnd = HeaderBytes + ((long)SectionCount * SectionEntryBytes);

        // Section table: every id once, its element size, aligned, in bounds, no overlap.
        Span<long> offsets = stackalloc long[SectionCount + 1];
        Span<long> counts = stackalloc long[SectionCount + 1];
        Span<long> sorted = stackalloc long[SectionCount];
        Span<long> ends = stackalloc long[SectionCount];
        int k = 0; // non-empty sections entered in sorted/ends
        foreach ((MappedSection id, uint elem, long offset, long count) in header.Sections)
        {
            uint n = (uint)id;
            if (n < 1 || n > SectionCount) throw Invalid($"T3M: unknown section id {n}");
            if (offsets[(int)n] != 0) throw Invalid($"T3M: section {id} appears twice");
            if (elem != ElementSize(id)) throw Invalid($"T3M: section {id} has element size {elem}, expected {ElementSize(id)}");
            if (offset < tableEnd || offset % SectionAlignment != 0)
            {
                throw Invalid($"T3M: section {id} offset {offset} is not a {SectionAlignment}-byte boundary after the section table");
            }
            if (count < 0 || count > int.MaxValue || offset > length || count > (length - offset) / elem)
            {
                throw Invalid($"T3M: section {id} ({count} × {elem} bytes at {offset}) runs past the end of the {length}-byte file");
            }
            offsets[(int)n] = offset;
            counts[(int)n] = count;
            // An empty section occupies no bytes (the writer places it at the next section's
            // offset), so it cannot overlap anything and stays out of the overlap check.
            if (count == 0) continue;
            sorted[k] = offset;
            ends[k] = offset + (count * elem);
            k++;
        }
        // Insertion sort by offset (at most 13 entries), carrying the ends along; then check adjacency.
        for (int i = 1; i < k; i++)
        {
            long o = sorted[i];
            long e = ends[i];
            int j = i - 1;
            while (j >= 0 && sorted[j] > o)
            {
                sorted[j + 1] = sorted[j];
                ends[j + 1] = ends[j];
                j--;
            }
            sorted[j + 1] = o;
            ends[j + 1] = e;
        }
        for (int i = 1; i < k; i++)
        {
            if (ends[i - 1] > sorted[i]) throw Invalid("T3M: sections overlap");
        }

        // Count relations.
        int nStars = header.NumStars;
        int nSlots = header.NumSlots;
        DatabaseProperties props = header.Props;
        int nPatterns = (int)counts[(int)MappedSection.PatKeyHash];
        foreach (MappedSection id in (ReadOnlySpan<MappedSection>)
                 [MappedSection.StarX, MappedSection.StarY, MappedSection.StarZ, MappedSection.StarId,
                  MappedSection.StarMag, MappedSection.StarRa, MappedSection.StarDec, MappedSection.CellStars])
        {
            if (counts[(int)id] != nStars) throw Invalid($"T3M: section {id} has {counts[(int)id]} entries for {nStars} stars");
        }
        if (counts[(int)MappedSection.CellOffsets] != ((long)header.NLat * header.NLon) + 1)
        {
            throw Invalid($"T3M: CellOffsets has {counts[(int)MappedSection.CellOffsets]} entries for a {header.NLat}×{header.NLon} grid");
        }
        if (counts[(int)MappedSection.PatStars] != nPatterns || counts[(int)MappedSection.PatLargestEdge] != nPatterns)
        {
            throw Invalid("T3M: the pattern sections have different lengths");
        }
        // props.num_patterns is a build statistic: tetra3's validate only bounds it by the table size
        // (database.rs:687), so it need not equal the occupied-slot count; SolverDatabase.Validate
        // below checks that bound.
        if (nPatterns > nSlots) throw Invalid($"T3M: {nPatterns} pattern entries exceed the pattern table size ({nSlots})");
        if ((long)nPatterns * 4 > int.MaxValue) throw Invalid($"T3M: {nPatterns} pattern entries do not fit in memory");
        long nBlocks = ((long)nSlots + PatternCatalog.SlotsPerBlock - 1) / PatternCatalog.SlotsPerBlock;
        if (counts[(int)MappedSection.PatternRank] != nBlocks)
        {
            throw Invalid($"T3M: PatternRank has {counts[(int)MappedSection.PatternRank]} blocks, expected {nBlocks} for {nSlots} slots");
        }
        if (nPatterns > 0 ? header.MaxStarIndex >= (uint)nStars : header.MaxStarIndex != uint.MaxValue)
        {
            throw Invalid($"T3M: stored largest pattern star index {header.MaxStarIndex} is out of range for {nStars} stars");
        }

        // Views.
        SectionView<float> x = View<float>(p, offsets, counts, MappedSection.StarX, owner);
        SectionView<float> y = View<float>(p, offsets, counts, MappedSection.StarY, owner);
        SectionView<float> z = View<float>(p, offsets, counts, MappedSection.StarZ, owner);
        SectionView<RankBlock> blocks = View<RankBlock>(p, offsets, counts, MappedSection.PatternRank, owner);
        SectionView<ushort> keyHash = View<ushort>(p, offsets, counts, MappedSection.PatKeyHash, owner);
        var patStars = SectionView<uint>.Native((uint*)(p + offsets[(int)MappedSection.PatStars]), nPatterns * 4, owner);
        SectionView<float> edges = View<float>(p, offsets, counts, MappedSection.PatLargestEdge, owner);

        ValidateRankDirectory(blocks.Span, nSlots, nPatterns);

        // Every occupied entry is indexed straight into the star vectors during probing, so, as in
        // tetra3's validate (database.rs:695-707), every star index is checked here, at load, and
        // must also agree with the header's stored largest index.
        if (nPatterns > 0)
        {
            uint max = workers > 1 ? MaxIndexParallel(patStars, workers) : MaxIndex(patStars.Span);
            if (max >= (uint)nStars)
            {
                throw Invalid($"T3M: pattern entry references star index {max} past the {nStars}-star table");
            }
            if (max != header.MaxStarIndex)
            {
                throw Invalid($"T3M: largest pattern star index is {max} but the header says {header.MaxStarIndex}");
            }
        }

        StarCatalog catalog = StarCatalog.FromSections(
            header.Nside,
            header.NLat,
            header.NLon,
            View<long>(p, offsets, counts, MappedSection.StarId, owner),
            View<float>(p, offsets, counts, MappedSection.StarRa, owner),
            View<float>(p, offsets, counts, MappedSection.StarDec, owner),
            View<float>(p, offsets, counts, MappedSection.StarMag, owner),
            View<uint>(p, offsets, counts, MappedSection.CellOffsets, owner),
            View<uint>(p, offsets, counts, MappedSection.CellStars, owner),
            owner);
        PatternCatalog patterns = PatternCatalog.FromSections(nSlots, blocks, keyHash, patStars, edges, owner);

        // SolverDatabase keeps tetra3's array-of-structs vectors and its own id list: those two are
        // copied (n_stars × 20 bytes); the SoA vectors stay available as views on the owner.
        owner.SetVectors(x, y, z);
        var vectors = new Float3[nStars];
        ReadOnlySpan<float> xs = x.Span;
        ReadOnlySpan<float> ys = y.Span;
        ReadOnlySpan<float> zs = z.Span;
        for (int i = 0; i < nStars; i++) vectors[i] = new Float3(xs[i], ys[i], zs[i]);
        long[] ids = catalog.IdSection.ToArray();

        var db = new SolverDatabase(catalog, vectors, ids, patterns, props);
        db.Validate(scanPatternIndices: false);
        return db;
    }

    /// <summary>
    /// Every block's prefix count equals the occupied slots before it, no bit is set at or past
    /// <paramref name="nSlots"/>, and the last block's rank plus popcount is the entry count. A bad
    /// prefix would index the entry sections out of range at probe time.
    /// </summary>
    private static void ValidateRankDirectory(ReadOnlySpan<RankBlock> blocks, int nSlots, int nPatterns)
    {
        ulong acc = 0;
        for (int bi = 0; bi < blocks.Length; bi++)
        {
            ref readonly RankBlock blk = ref blocks[bi];
            if (blk.Rank != acc) throw Invalid($"T3M: rank block {bi} has prefix {blk.Rank}, expected {acc}");
            for (int w = 0; w < PatternCatalog.WordsPerBlock; w++)
            {
                ulong word = blk.Bits[w];
                long firstSlot = ((long)bi * PatternCatalog.SlotsPerBlock) + (w * 64L);
                long valid = Math.Clamp(nSlots - firstSlot, 0, 64);
                if (valid < 64 && (word >> (int)valid) != 0)
                {
                    throw Invalid("T3M: occupancy bit set past the end of the table");
                }
                acc += (ulong)BitOperations.PopCount(word);
            }
        }
        if (acc != (ulong)nPatterns)
        {
            throw Invalid($"T3M: rank directory counts {acc} occupied slots but {nPatterns} entries are stored");
        }
    }

    // ── Helpers ──

    private static SectionView<T> View<T>(byte* p, ReadOnlySpan<long> offsets, ReadOnlySpan<long> counts, MappedSection id, MappedStarDb owner)
        where T : unmanaged =>
        SectionView<T>.Native((T*)(p + offsets[(int)id]), (int)counts[(int)id], owner);

    /// <summary>
    /// <see cref="MaxIndex"/> over up to <paramref name="workers"/> threads, one contiguous part each,
    /// partial maxima combined (tetra3's <c>parallel</c> <c>max_star_index</c>); the same value.
    /// </summary>
    private static uint MaxIndexParallel(SectionView<uint> v, int workers)
    {
        int n = v.Length;
        int parts = ParallelParts.Parts(n, workers, 1024);
        uint[] partial = new uint[parts];
        ParallelParts.For(parts, i =>
        {
            (int a, int b) = ParallelParts.Chunk(n, parts, i);
            partial[i] = MaxIndex(v.Span[a..b]);
        });
        uint max = 0;
        foreach (uint m in partial) max = Math.Max(max, m);
        return max;
    }

    /// <summary>Largest value of <paramref name="v"/> (0 when empty); four independent maxima, then combined.</summary>
    private static uint MaxIndex(ReadOnlySpan<uint> v)
    {
        uint m0 = 0, m1 = 0, m2 = 0, m3 = 0;
        int i = 0;
        for (; i + 4 <= v.Length; i += 4)
        {
            m0 = Math.Max(m0, v[i]);
            m1 = Math.Max(m1, v[i + 1]);
            m2 = Math.Max(m2, v[i + 2]);
            m3 = Math.Max(m3, v[i + 3]);
        }
        for (; i < v.Length; i++) m0 = Math.Max(m0, v[i]);
        return Math.Max(Math.Max(m0, m1), Math.Max(m2, m3));
    }

    private static Span<byte> SectionBytes(Span<byte> file, ReadOnlySpan<long> offsets, ReadOnlySpan<long> counts, MappedSection id) =>
        file.Slice((int)offsets[(int)id], (int)(counts[(int)id] * ElementSize(id)));

    private static Span<T> Section<T>(Span<byte> file, ReadOnlySpan<long> offsets, ReadOnlySpan<long> counts, MappedSection id)
        where T : struct =>
        MemoryMarshal.Cast<byte, T>(SectionBytes(file, offsets, counts, id));

    private static long AlignUp(long v, int a) => (v + a - 1) / a * a;

    private static void WriteProps(Span<byte> d, DatabaseProperties p)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(d, p.PatternBins);
        BinaryPrimitives.WriteSingleLittleEndian(d[4..], p.PatternMaxError);
        BinaryPrimitives.WriteSingleLittleEndian(d[8..], p.MaxFovRad);
        BinaryPrimitives.WriteSingleLittleEndian(d[12..], p.MinFovRad);
        BinaryPrimitives.WriteSingleLittleEndian(d[16..], p.StarMaxMagnitude);
        BinaryPrimitives.WriteUInt32LittleEndian(d[20..], p.NumPatterns);
        BinaryPrimitives.WriteUInt16LittleEndian(d[24..], p.EpochEquinox);
        BinaryPrimitives.WriteUInt16LittleEndian(d[26..], 0);
        BinaryPrimitives.WriteSingleLittleEndian(d[28..], p.EpochProperMotionYear);
        BinaryPrimitives.WriteUInt32LittleEndian(d[32..], p.VerificationStarsPerFov);
        BinaryPrimitives.WriteUInt32LittleEndian(d[36..], p.LatticeFieldOversampling);
        BinaryPrimitives.WriteUInt32LittleEndian(d[40..], p.PatternsPerLatticeField);
    }

    private static DatabaseProperties ReadProps(ReadOnlySpan<byte> d) => new()
    {
        PatternBins = BinaryPrimitives.ReadUInt32LittleEndian(d),
        PatternMaxError = BinaryPrimitives.ReadSingleLittleEndian(d[4..]),
        MaxFovRad = BinaryPrimitives.ReadSingleLittleEndian(d[8..]),
        MinFovRad = BinaryPrimitives.ReadSingleLittleEndian(d[12..]),
        StarMaxMagnitude = BinaryPrimitives.ReadSingleLittleEndian(d[16..]),
        NumPatterns = BinaryPrimitives.ReadUInt32LittleEndian(d[20..]),
        EpochEquinox = BinaryPrimitives.ReadUInt16LittleEndian(d[24..]),
        EpochProperMotionYear = BinaryPrimitives.ReadSingleLittleEndian(d[28..]),
        VerificationStarsPerFov = BinaryPrimitives.ReadUInt32LittleEndian(d[32..]),
        LatticeFieldOversampling = BinaryPrimitives.ReadUInt32LittleEndian(d[36..]),
        PatternsPerLatticeField = BinaryPrimitives.ReadUInt32LittleEndian(d[40..]),
    };

    private static void RequireLittleEndian()
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("T3M is read in place and needs a little-endian host");
    }

    private static Tetra3Exception Truncated(long length) =>
        Invalid($"T3M file truncated: {length} bytes, the header alone needs {HeaderBytes}");

    private static Tetra3Exception Invalid(string detail) => Tetra3Exception.InvalidInput(detail);
}
