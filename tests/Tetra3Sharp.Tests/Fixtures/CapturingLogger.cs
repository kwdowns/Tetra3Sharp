using Microsoft.Extensions.Logging;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>One captured log message: level, event ID, rendered text and its structured values.</summary>
internal sealed record LogEntry(LogLevel Level, EventId EventId, string Text, IReadOnlyDictionary<string, object?> Values);

/// <summary>Records the messages logged on the creating thread at or above a minimum level.</summary>
internal sealed class CapturingLogger(LogLevel minLevel) : ILogger
{
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private readonly List<LogEntry> _entries = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= minLevel;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (Environment.CurrentManagedThreadId != _thread || !IsEnabled(logLevel)) return;
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
        {
            foreach (KeyValuePair<string, object?> kv in pairs) values[kv.Key] = kv.Value;
        }
        lock (_entries) _entries.Add(new LogEntry(logLevel, eventId, formatter(state, exception), values));
    }

    /// <summary>The entries captured since the last call, oldest first.</summary>
    public List<LogEntry> Take()
    {
        lock (_entries)
        {
            List<LogEntry> copy = [.. _entries];
            _entries.Clear();
            return copy;
        }
    }

    /// <summary>The single entry with <paramref name="eventId"/> in <paramref name="entries"/>.</summary>
    public static LogEntry Single(IEnumerable<LogEntry> entries, int eventId) => Xunit.Assert.Single(entries, e => e.EventId.Id == eventId);
}
