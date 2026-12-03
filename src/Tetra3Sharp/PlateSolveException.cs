// Ported to C# from tetra3 0.14.0 (src/error.rs), MIT AND Apache-2.0; modified by Kyle Downs, 2026.

namespace Tetra3Sharp;

/// <summary>
/// tetra3's <c>Error</c>. Thrown only at load, build and configuration time; the solve and
/// extraction hot paths report failures as status values instead.
/// The message is formatted as the Rust <c>Display</c> impl does (<c>"invalid input: …"</c>).
/// </summary>
public sealed class PlateSolveException : Exception
{
    public PlateSolveException()
        : this(PlateSolveErrorKind.InvalidInput, string.Empty)
    {
    }

    public PlateSolveException(string message)
        : this(PlateSolveErrorKind.InvalidInput, message)
    {
    }

    public PlateSolveException(string message, Exception innerException)
        : this(PlateSolveErrorKind.InvalidInput, message, innerException)
    {
    }

    public PlateSolveException(PlateSolveErrorKind kind, string detail, Exception? innerException = null)
        : base(Format(kind, detail), innerException)
    {
        Kind = kind;
        Detail = detail;
    }

    /// <summary>Which <c>Error</c> variant this is.</summary>
    public PlateSolveErrorKind Kind { get; }

    /// <summary>The variant's payload (the text after the <c>"…: "</c> prefix).</summary>
    public string Detail { get; }

    /// <summary><c>Error::Io(e)</c>.</summary>
    public static PlateSolveException Io(IOException e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(PlateSolveErrorKind.Io, e.Message, e);
    }

    /// <summary><c>Error::Postcard(e)</c>.</summary>
    public static PlateSolveException Postcard(string detail) => new(PlateSolveErrorKind.Postcard, detail);

    /// <summary><c>Error::InvalidCatalog(s)</c>.</summary>
    public static PlateSolveException InvalidCatalog(string detail) => new(PlateSolveErrorKind.InvalidCatalog, detail);

    /// <summary><c>Error::InvalidInput(s)</c>.</summary>
    public static PlateSolveException InvalidInput(string detail) => new(PlateSolveErrorKind.InvalidInput, detail);

    private static string Format(PlateSolveErrorKind kind, string detail) => kind switch
    {
        PlateSolveErrorKind.Io => "I/O error: " + detail,
        PlateSolveErrorKind.Postcard => "postcard error: " + detail,
        PlateSolveErrorKind.InvalidCatalog => "invalid catalog: " + detail,
        _ => "invalid input: " + detail,
    };
}
