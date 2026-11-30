using System.Text;
using System.Text.Json;

namespace Arch.Extended.Inspector.Tracing;

/// <summary>
///     The <see cref="ChromeTraceExporter"/> class
///     writes spans in the Trace Event format, which can be opened in <c>https://ui.perfetto.dev</c>, <c>chrome://tracing</c> and Speedscope.
/// </summary>
public static class ChromeTraceExporter
{
    private const int ProcessId = 1;

    /// <summary>
    ///     Writes spans as JSON, one track per thread.
    /// </summary>
    /// <param name="events">The spans.</param>
    /// <param name="output">The <see cref="Stream"/> to write to, it stays open.</param>
    public static void Write(IReadOnlyList<TraceEvent> events, Stream output)
    {
        using var writer = new Utf8JsonWriter(output);
        var origin = events.Count == 0 ? 0 : events.Min(e => e.StartTimestamp);

        writer.WriteStartObject();
        writer.WriteString("displayTimeUnit", "ms");
        writer.WriteStartArray("traceEvents");

        WriteThreadNames(writer, events);
        foreach (var span in events)
        {
            WriteSpan(writer, span, origin);
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <summary>
    ///     Writes spans as JSON into a string.
    /// </summary>
    /// <param name="events">The spans.</param>
    /// <returns>The JSON.</returns>
    public static string ToJson(IReadOnlyList<TraceEvent> events)
    {
        using var stream = new MemoryStream();
        Write(events, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>
    ///     Writes one metadata event per thread, which makes the viewer label the tracks with thread names instead of ids.
    /// </summary>
    private static void WriteThreadNames(Utf8JsonWriter writer, IReadOnlyList<TraceEvent> events)
    {
        foreach (var thread in events.GroupBy(e => e.ThreadId))
        {
            var name = thread.First().ThreadName;

            writer.WriteStartObject();
            writer.WriteString("name", "thread_name");
            writer.WriteString("ph", "M");
            writer.WriteNumber("pid", ProcessId);
            writer.WriteNumber("tid", thread.Key);
            writer.WriteStartObject("args");
            writer.WriteString("name", string.IsNullOrEmpty(name) ? $"Thread {thread.Key}" : name);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }

    /// <summary>
    ///     Writes a span as a complete event (<c>ph: X</c>) with its start relative to <paramref name="origin"/>, so that the viewer starts at zero.
    /// </summary>
    private static void WriteSpan(Utf8JsonWriter writer, TraceEvent span, long origin)
    {
        writer.WriteStartObject();
        writer.WriteString("name", span.Name);
        writer.WriteString("ph", "X");
        writer.WriteNumber("pid", ProcessId);
        writer.WriteNumber("tid", span.ThreadId);
        writer.WriteNumber("ts", StopwatchTime.ToMicroseconds(span.StartTimestamp - origin));
        writer.WriteNumber("dur", StopwatchTime.ToMicroseconds(span.EndTimestamp - span.StartTimestamp));
        writer.WriteStartObject("args");
        writer.WriteNumber("core", span.Core);
        writer.WriteEndObject();
        writer.WriteEndObject();
    }
}
