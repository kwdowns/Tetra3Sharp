namespace Tetra3Sharp;

/// <summary>
/// The library's error. Thrown only at load, build and configuration time; the solve and
/// extraction hot paths report failures as status values instead.
/// The message is the kind's prefix and the detail (<c>"invalid input: …"</c>), the same text
/// tetra3rs reports.
/// </summary>
public sealed class Tetra3Exception : Exception
{
    public Tetra3Exception()
        : this(Tetra3ErrorKind.InvalidInput, string.Empty)
    {
    }

    public Tetra3Exception(string message)
        : this(Tetra3ErrorKind.InvalidInput, message)
    {
    }

    public Tetra3Exception(string message, Exception innerException)
        : this(Tetra3ErrorKind.InvalidInput, message, innerException)
    {
    }

    public Tetra3Exception(Tetra3ErrorKind kind, string detail, Exception? innerException = null)
        : base(Format(kind, detail), innerException)
    {
        Kind = kind;
        Detail = detail;
    }

    /// <summary>The kind of error.</summary>
    public Tetra3ErrorKind Kind { get; }

    /// <summary>The detail (the text after the <c>"…: "</c> prefix).</summary>
    public string Detail { get; }

    /// <summary>An <see cref="Tetra3ErrorKind.Io"/> error for <paramref name="e"/>.</summary>
    public static Tetra3Exception Io(IOException e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(Tetra3ErrorKind.Io, e.Message, e);
    }

    /// <summary>
    /// Whether <paramref name="e"/> is a failure of a file-system call that is reported as an
    /// <see cref="Tetra3ErrorKind.Io"/> error (I/O, access denied, an empty or malformed path).
    /// </summary>
    internal static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException
        || (e is ArgumentException && e is not ArgumentNullException);

    /// <summary>An <see cref="Tetra3ErrorKind.Io"/> error for a failure <see cref="IsFileError"/> accepts.</summary>
    internal static Tetra3Exception FromFileError(Exception e) =>
        Io(e as IOException ?? new IOException(e.Message, e));

    /// <summary>A <see cref="Tetra3ErrorKind.Postcard"/> error (undecodable file bytes).</summary>
    public static Tetra3Exception Postcard(string detail) => new(Tetra3ErrorKind.Postcard, detail);

    /// <summary>An <see cref="Tetra3ErrorKind.InvalidCatalog"/> error.</summary>
    public static Tetra3Exception InvalidCatalog(string detail) => new(Tetra3ErrorKind.InvalidCatalog, detail);

    /// <summary>An <see cref="Tetra3ErrorKind.InvalidInput"/> error.</summary>
    public static Tetra3Exception InvalidInput(string detail) => new(Tetra3ErrorKind.InvalidInput, detail);

    private static string Format(Tetra3ErrorKind kind, string detail) => kind switch
    {
        Tetra3ErrorKind.Io => "I/O error: " + detail,
        Tetra3ErrorKind.Postcard => "postcard error: " + detail,
        Tetra3ErrorKind.InvalidCatalog => "invalid catalog: " + detail,
        _ => "invalid input: " + detail,
    };
}
