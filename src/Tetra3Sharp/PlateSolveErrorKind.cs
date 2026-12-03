// Ported to C# from tetra3 0.14.0 (src/error.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>The variants of tetra3's <c>Error</c> enum.</summary>
public enum PlateSolveErrorKind
{
    /// <summary>File I/O failure (opening or reading a database/catalog file).</summary>
    Io,

    /// <summary><c>postcard</c> serialization or deserialization failed (T3DB import/export).</summary>
    Postcard,

    /// <summary>Catalog file failed to load (wrong magic, unsupported version, etc.).</summary>
    InvalidCatalog,

    /// <summary>Caller-supplied input failed validation.</summary>
    InvalidInput,
}
