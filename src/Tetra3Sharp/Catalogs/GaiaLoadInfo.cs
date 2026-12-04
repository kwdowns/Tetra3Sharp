using System.Buffers;
using System.Buffers.Binary;

namespace Tetra3Sharp.Catalogs;

/// <summary>What <see cref="GaiaCatalog.LoadGaiaBinary(string, out GaiaLoadInfo)"/> reported (the Rust loader logs these).</summary>
internal readonly record struct GaiaLoadInfo(ulong NumRecords, long NonFiniteSkipped, ulong TrailingBytes);
