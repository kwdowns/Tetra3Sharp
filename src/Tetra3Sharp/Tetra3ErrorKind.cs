namespace Tetra3Sharp;

/// <summary>The kinds of error a <see cref="Tetra3Exception"/> reports.</summary>
public enum Tetra3ErrorKind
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
