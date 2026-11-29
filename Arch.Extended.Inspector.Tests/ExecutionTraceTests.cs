using NUnit.Framework;
using Arch.Extended.Inspector.Tracing;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class ExecutionTraceTests
{
    [Test]
    public void RecordsSpansOfTheCurrentThread()
    {
        var trace = new ExecutionTrace();

        var start = ExecutionTrace.GetTimestamp();
        trace.Record("first", start, start + 10);
        trace.Record("second", start + 20, start + 30);

        var events = trace.Capture();

        Assert.That(events.Select(e => e.Name), Is.EqualTo(new[] { "first", "second" }));
        Assert.That(events.Select(e => e.ThreadId), Is.All.EqualTo(Environment.CurrentManagedThreadId));
        Assert.That(events[0].StartTimestamp, Is.EqualTo(start));
        Assert.That(events[0].EndTimestamp, Is.EqualTo(start + 10));
        Assert.That(events[0].Core, Is.GreaterThanOrEqualTo(0));
    }

    [Test]
    public void ScopeRecordsASpanWhenDisposed()
    {
        var trace = new ExecutionTrace();

        using (trace.Begin("scoped"))
        {
            Thread.SpinWait(1000);
        }

        var span = trace.Capture().Single();

        Assert.That(span.Name, Is.EqualTo("scoped"));
        Assert.That(span.EndTimestamp, Is.GreaterThan(span.StartTimestamp));
        Assert.That(span.Duration, Is.GreaterThan(TimeSpan.Zero));
    }

    [Test]
    public void RecordsASpanFromItsDuration()
    {
        var trace = new ExecutionTrace();

        var before = ExecutionTrace.GetTimestamp();
        trace.RecordElapsed("elapsed", TimeSpan.FromMilliseconds(5));
        var after = ExecutionTrace.GetTimestamp();

        var span = trace.Capture().Single();

        Assert.That(span.Duration, Is.EqualTo(TimeSpan.FromMilliseconds(5)).Within(TimeSpan.FromMicroseconds(10)));
        Assert.That(span.EndTimestamp, Is.InRange(before, after));
    }

    [Test]
    public void RecordsNothingWhileDisabled()
    {
        var trace = new ExecutionTrace { Enabled = false };

        trace.Record("ignored", 1, 2);

        Assert.That(trace.Capture(), Is.Empty);
    }

    [Test]
    public void ClearForgetsEarlierSpans()
    {
        var trace = new ExecutionTrace();
        trace.Record("old", ExecutionTrace.GetTimestamp());

        trace.Clear();
        Thread.Sleep(5);
        trace.Record("new", ExecutionTrace.GetTimestamp());

        Assert.That(trace.Capture().Select(e => e.Name), Is.EqualTo(new[] { "new" }));
    }

    [Test]
    public void CaptureCanSkipOldSpans()
    {
        var trace = new ExecutionTrace();
        trace.Record("old", 100, 200);
        trace.Record("new", 300, 400);

        Assert.That(trace.Capture(endedAfter: 250).Select(e => e.Name), Is.EqualTo(new[] { "new" }));
    }

    [Test]
    public void KeepsTheLatestSpansIfTheBufferIsFull()
    {
        var trace = new ExecutionTrace(capacityPerThread: 4);

        for (var index = 0; index < 10; index++)
        {
            trace.Record($"span{index}", index, index);
        }

        Assert.That(trace.Capture().Select(e => e.Name), Is.EqualTo(new[] { "span6", "span7", "span8", "span9" }));
    }

    [Test]
    public void RejectsAnInvalidCapacity()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new ExecutionTrace(0));
    }

    [Test]
    public void EveryThreadRecordsIntoItsOwnBuffer()
    {
        var trace = new ExecutionTrace();

        var threads = Enumerable.Range(0, 4)
            .Select(thread => new Thread(() =>
            {
                for (var index = 0; index < 100; index++)
                {
                    trace.Record($"t{thread}", index, index + 1);
                }
            }) { Name = $"worker-{thread}" })
            .ToArray();
        foreach (var thread in threads)
        {
            thread.Start();
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }

        var events = trace.Capture();

        Assert.That(events, Has.Count.EqualTo(400));
        Assert.That(events.Select(e => e.ThreadId).Distinct().Count(), Is.EqualTo(4));
        Assert.That(events.All(e => e.ThreadName == $"worker-{e.Name.Substring(1)}"), Is.True);
    }

    [Test]
    public void ReadersNeverSeeATornSpan()
    {
        var trace = new ExecutionTrace(capacityPerThread: 64);
        using var stop = new CancellationTokenSource();

        // A span is consistent if its name belongs to its timestamps, a torn one would mix two spans.
        var writer = new Thread(() =>
        {
            long index = 0;
            while (!stop.IsCancellationRequested)
            {
                trace.Record("e" + index, index, index + 1);
                index++;
            }
        });
        writer.Start();

        var inconsistent = 0;
        var captured = 0;
        var deadline = DateTime.UtcNow.AddMilliseconds(300);
        while (DateTime.UtcNow < deadline)
        {
            foreach (var span in trace.Capture(endedAfter: long.MinValue))
            {
                captured++;
                if (span.Name != "e" + span.StartTimestamp || span.EndTimestamp != span.StartTimestamp + 1)
                {
                    inconsistent++;
                }
            }
        }

        stop.Cancel();
        writer.Join();

        Assert.That(captured, Is.GreaterThan(0));
        Assert.That(inconsistent, Is.Zero);
    }
}
