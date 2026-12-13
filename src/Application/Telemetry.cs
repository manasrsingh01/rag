using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace LocalRag.Application;

/// <summary>Times and counts, never text, names, or paths. Nothing is collected unless a local address for it is set.</summary>
public static class Telemetry
{
    public const string Name = "LocalRag";
    private static readonly Meter Source = new(Name);
    private static readonly Histogram<double> Answers = Source.CreateHistogram<double>("localrag.answer.duration", "s", "Time per step of an answer");
    private static readonly Histogram<double> Imports = Source.CreateHistogram<double>("localrag.import.duration", "s", "Time per step of an import");
    private static readonly Counter<long> Failures = Source.CreateCounter<long>("localrag.failures", description: "Failed steps by error code");

    /// <summary>Measures until it is disposed. Steps: rewrite, embed, search, rerank, calculate, first_word, total.</summary>
    public static Timing Answer(string step) => new(step, Stopwatch.GetTimestamp());
    public static void Answer(string step, long milliseconds) => Answers.Record(milliseconds / 1000.0, new KeyValuePair<string, object?>("step", step));
    public static void Import(string step, long milliseconds) => Imports.Record(milliseconds / 1000.0, new KeyValuePair<string, object?>("step", step));
    public static void Failed(string part, string code) => Failures.Add(1, new("part", part), new("code", code));

    public readonly struct Timing(string step, long start) : IDisposable
    {
        public void Dispose() => Answer(step, (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds);
    }
}
