using LocalRag.Application;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace LocalRag.Infrastructure;

/// <summary>
/// Our own messages are written to be safe. Those of libraries can contain file paths, questions, or document text,
/// so for them only the source, event number, and kind of error are written.
/// </summary>
internal sealed class PrivateFormatter() : ConsoleFormatter(Name)
{
    public new const string Name = "private";

    public override void Write<TState>(in LogEntry<TState> entry, IExternalScopeProvider? scopes, TextWriter output)
    {
        var own = entry.Category.StartsWith("LocalRag.", StringComparison.Ordinal) && entry.Exception is null && entry.EventId.Id == 0;
        var text = own ? entry.Formatter(entry.State, null) : $"event {entry.EventId.Id} {entry.EventId.Name}{(entry.Exception is null ? "" : $" {SafeError.Describe(entry.Exception)}")}";
        output.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {entry.LogLevel} {entry.Category}: {text}");
    }
}
