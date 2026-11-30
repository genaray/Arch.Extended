using System.Text.Json;
using Arch.Extended.Inspector.Tracing;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class ChromeTraceExporterTests
{
    [Test]
    public void WritesAnEmptyTrace()
    {
        using var document = JsonDocument.Parse(ChromeTraceExporter.ToJson(Array.Empty<TraceEvent>()));

        Assert.That(document.RootElement.GetProperty("traceEvents").GetArrayLength(), Is.Zero);
    }

    [Test]
    public void WritesOneCompleteEventPerSpanRelativeToTheFirstOne()
    {
        var start = ExecutionTrace.GetTimestamp();
        var events = new[]
        {
            new TraceEvent("Movement", 7, "worker", 3, start, start + System.Diagnostics.Stopwatch.Frequency / 1000),
            new TraceEvent("Physics", 7, "worker", 4, start + System.Diagnostics.Stopwatch.Frequency / 500, start + System.Diagnostics.Stopwatch.Frequency / 250)
        };

        using var document = JsonDocument.Parse(ChromeTraceExporter.ToJson(events));
        var spans = document.RootElement.GetProperty("traceEvents").EnumerateArray().Where(e => e.GetProperty("ph").GetString() == "X").ToArray();

        Assert.That(spans, Has.Length.EqualTo(2));
        Assert.That(spans[0].GetProperty("name").GetString(), Is.EqualTo("Movement"));
        Assert.That(spans[0].GetProperty("tid").GetInt32(), Is.EqualTo(7));
        Assert.That(spans[0].GetProperty("ts").GetDouble(), Is.Zero);
        Assert.That(spans[0].GetProperty("dur").GetDouble(), Is.EqualTo(1000).Within(1));
        Assert.That(spans[0].GetProperty("args").GetProperty("core").GetInt32(), Is.EqualTo(3));
        Assert.That(spans[1].GetProperty("ts").GetDouble(), Is.EqualTo(2000).Within(1));
    }

    [Test]
    public void NamesEveryThreadOnce()
    {
        var events = new[]
        {
            new TraceEvent("a", 1, "worker", 0, 0, 1),
            new TraceEvent("b", 1, "worker", 0, 2, 3),
            new TraceEvent("c", 2, null, 0, 0, 1)
        };

        using var document = JsonDocument.Parse(ChromeTraceExporter.ToJson(events));
        var names = document.RootElement.GetProperty("traceEvents").EnumerateArray()
            .Where(e => e.GetProperty("ph").GetString() == "M")
            .ToDictionary(e => e.GetProperty("tid").GetInt32(), e => e.GetProperty("args").GetProperty("name").GetString());

        Assert.That(names, Is.EqualTo(new Dictionary<int, string?> { [1] = "worker", [2] = "Thread 2" }));
    }

    [Test]
    public void EscapesNames()
    {
        var events = new[] { new TraceEvent("a \"quoted\" \\ name", 1, null, 0, 0, 1) };

        using var document = JsonDocument.Parse(ChromeTraceExporter.ToJson(events));
        var span = document.RootElement.GetProperty("traceEvents").EnumerateArray().Single(e => e.GetProperty("ph").GetString() == "X");

        Assert.That(span.GetProperty("name").GetString(), Is.EqualTo("a \"quoted\" \\ name"));
    }
}
