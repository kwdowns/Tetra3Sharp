// Ported to C# from tetra3 0.14.0 (src/catalogs/gaia.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

using System.Buffers;
using System.Buffers.Binary;

namespace Tetra3Sharp.Catalogs;

/// <summary>What <see cref="GaiaCatalog.LoadGaiaBinary(string, out GaiaLoadInfo)"/> reported (the Rust loader logs these).</summary>
internal readonly record struct GaiaLoadInfo(ulong NumRecords, long NonFiniteSkipped, ulong TrailingBytes);
