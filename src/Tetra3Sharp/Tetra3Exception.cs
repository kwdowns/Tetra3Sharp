// Ported to C# from tetra3 0.14.0 (src/error.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>
/// tetra3's <c>Error</c>. Thrown only at load, build and configuration time; the solve and
/// extraction hot paths report failures as status values instead.
/// The message is formatted as the Rust <c>Display</c> impl does (<c>"invalid input: …"</c>).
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

    /// <summary>Which <c>Error</c> variant this is.</summary>
    public Tetra3ErrorKind Kind { get; }

    /// <summary>The variant's payload (the text after the <c>"…: "</c> prefix).</summary>
    public string Detail { get; }

    /// <summary><c>Error::Io(e)</c>.</summary>
    public static Tetra3Exception Io(IOException e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(Tetra3ErrorKind.Io, e.Message, e);
    }

    /// <summary>
    /// Whether <paramref name="e"/> is a failure of a file-system call that Rust's <c>std::fs</c> would
    /// report as an <c>io::Error</c> (I/O, access denied, an empty or malformed path).
    /// </summary>
    internal static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or NotSupportedException
        || (e is ArgumentException && e is not ArgumentNullException);

    /// <summary><c>Error::Io</c> for a failure <see cref="IsFileError"/> accepts.</summary>
    internal static Tetra3Exception FromFileError(Exception e) =>
        Io(e as IOException ?? new IOException(e.Message, e));

    /// <summary><c>Error::Postcard(e)</c>.</summary>
    public static Tetra3Exception Postcard(string detail) => new(Tetra3ErrorKind.Postcard, detail);

    /// <summary><c>Error::InvalidCatalog(s)</c>.</summary>
    public static Tetra3Exception InvalidCatalog(string detail) => new(Tetra3ErrorKind.InvalidCatalog, detail);

    /// <summary><c>Error::InvalidInput(s)</c>.</summary>
    public static Tetra3Exception InvalidInput(string detail) => new(Tetra3ErrorKind.InvalidInput, detail);

    private static string Format(Tetra3ErrorKind kind, string detail) => kind switch
    {
        Tetra3ErrorKind.Io => "I/O error: " + detail,
        Tetra3ErrorKind.Postcard => "postcard error: " + detail,
        Tetra3ErrorKind.InvalidCatalog => "invalid catalog: " + detail,
        _ => "invalid input: " + detail,
    };
}
