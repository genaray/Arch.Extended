using System.Diagnostics;
using Arch.Extended.Inspector.Tracing;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class TraceAnalyzerTests
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMicroseconds(10);

    [Test]
    public void AnalyzesNothing()
    {
        var analysis = TraceAnalyzer.Analyze(Array.Empty<TraceEvent>());

        Assert.That(analysis.Window, Is.EqualTo(TimeSpan.Zero));
        Assert.That(analysis.Parallelism, Is.Zero);
        Assert.That(analysis.LoadImbalance, Is.Zero);
        Assert.That(analysis.Threads, Is.Empty);
        Assert.That(analysis.Cores, Is.Empty);
    }

    [Test]
    public void ComputesTheUtilizationOfAThread()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 50) }, Ms(0), Ms(100));

        var thread = analysis.Threads.Single();

        Assert.That(thread.Busy, Is.EqualTo(TimeSpan.FromMilliseconds(50)).Within(Tolerance));
        Assert.That(thread.Utilization, Is.EqualTo(0.5).Within(0.001));
        Assert.That(analysis.Parallelism, Is.EqualTo(0.5).Within(0.001));
    }

    [Test]
    public void UsesTheSpanOfTheEventsAsWindowByDefault()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 10, 30), Span(1, 0, 60, 110) });

        Assert.That(analysis.Window, Is.EqualTo(TimeSpan.FromMilliseconds(100)).Within(Tolerance));
        Assert.That(analysis.TotalWork, Is.EqualTo(TimeSpan.FromMilliseconds(70)).Within(Tolerance));
    }

    [Test]
    public void AddsUpTheThreadsToTheParallelism()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 100), Span(2, 1, 0, 100) }, Ms(0), Ms(100));

        Assert.That(analysis.Parallelism, Is.EqualTo(2).Within(0.001));
        Assert.That(analysis.LoadImbalance, Is.EqualTo(1).Within(0.001));
    }

    [Test]
    public void ReportsTheLoadImbalance()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 90), Span(2, 1, 0, 10) }, Ms(0), Ms(100));

        Assert.That(analysis.LoadImbalance, Is.EqualTo(1.8).Within(0.001));
        Assert.That(analysis.Threads.Select(thread => thread.ThreadId), Is.EqualTo(new[] { 1, 2 }));
    }

    [Test]
    public void CountsNestedSpansOnce()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 100, "group"), Span(1, 0, 20, 40, "system") }, Ms(0), Ms(100));

        Assert.That(analysis.Threads.Single().Busy, Is.EqualTo(TimeSpan.FromMilliseconds(100)).Within(Tolerance));
        Assert.That(analysis.Threads.Single().EventCount, Is.EqualTo(2));
    }

    [Test]
    public void CountsOverlappingSpansOnce()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 60), Span(1, 0, 40, 100) }, Ms(0), Ms(100));

        Assert.That(analysis.Threads.Single().Busy, Is.EqualTo(TimeSpan.FromMilliseconds(100)).Within(Tolerance));
    }

    [Test]
    public void CutsSpansAtTheWindow()
    {
        var analysis = TraceAnalyzer.Analyze(new[] { Span(1, 0, 0, 200), Span(2, 0, 300, 400) }, Ms(50), Ms(150));

        Assert.That(analysis.Threads.Single().Busy, Is.EqualTo(TimeSpan.FromMilliseconds(100)).Within(Tolerance));
        Assert.That(analysis.Threads.Single().Utilization, Is.EqualTo(1).Within(0.001));
    }

    [Test]
    public void CountsCoreMigrations()
    {
        var analysis = TraceAnalyzer.Analyze(
            new[] { Span(1, 1, 0, 10), Span(1, 1, 10, 20), Span(1, 2, 20, 30), Span(1, 1, 30, 40) },
            Ms(0),
            Ms(40));

        var thread = analysis.Threads.Single();

        Assert.That(thread.DistinctCores, Is.EqualTo(2));
        Assert.That(thread.CoreMigrations, Is.EqualTo(2));
    }

    [Test]
    public void ReportsTheBusyTimePerCoreAndIgnoresUnknownCores()
    {
        var analysis = TraceAnalyzer.Analyze(
            new[] { Span(1, 3, 0, 80), Span(2, 5, 0, 20), Span(3, -1, 0, 100) },
            Ms(0),
            Ms(100));

        Assert.That(analysis.Cores.Select(core => core.Core), Is.EqualTo(new[] { 3, 5 }));
        Assert.That(analysis.Cores[0].Utilization, Is.EqualTo(0.8).Within(0.001));
        Assert.That(analysis.Cores[1].EventCount, Is.EqualTo(1));
    }

    private static long Ms(long milliseconds)
    {
        return milliseconds * Stopwatch.Frequency / 1000;
    }

    private static TraceEvent Span(int threadId, int core, long startMs, long endMs, string name = "work")
    {
        return new TraceEvent(name, threadId, null, core, Ms(startMs), Ms(endMs));
    }
}
