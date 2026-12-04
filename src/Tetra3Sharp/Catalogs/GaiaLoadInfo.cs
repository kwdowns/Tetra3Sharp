using System.Buffers;
using System.Buffers.Binary;

namespace Tetra3Sharp.Catalogs;

/// <summary>What <see cref="GaiaCatalog.LoadGaiaBinary(string, out GaiaLoadInfo)"/> reported: the record count, the records skipped for non-finite values and the bytes left after the last whole record.</summary>
internal readonly record struct GaiaLoadInfo(ulong NumRecords, long NonFiniteSkipped, ulong TrailingBytes);
