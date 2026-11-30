using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Tracing;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Systems.Tests;

[TestFixture]
internal sealed class StateHistoryTests
{
    private static readonly WorldReport World = new(new WorldSnapshot(1, DateTimeOffset.UnixEpoch, Array.Empty<ArchetypeSnapshot>(), Array.Empty<ComponentUsage>(), 0), null, Array.Empty<Finding>());
    private static readonly TraceReport Trace = new(new TraceAnalysis(TimeSpan.Zero, TimeSpan.Zero, 2.5, 0, Array.Empty<ThreadActivity>(), Array.Empty<CoreActivity>()), Array.Empty<TraceEvent>(), 0, 0);

    [Test]
    public void KeepsTheNewestSamplesAndForgetsTheOldest()
    {
        var history = new StateHistory(3, 3);

        for (var index = 0; index < 5; index++)
        {
            history.AddSample(DateTimeOffset.UnixEpoch.AddSeconds(index), World, Trace, Roots(), Array.Empty<SystemTiming>());
        }

        Assert.That(history.Samples.Select(sample => sample.At), Is.EqualTo(new[] { 2, 3, 4 }.Select(second => DateTimeOffset.UnixEpoch.AddSeconds(second))));
    }

    [Test]
    public void KeepsTheNewestFramesAndForgetsTheOldest()
    {
        var history = new StateHistory(3, 2);

        for (var index = 1; index <= 4; index++)
        {
            history.AddFrame(Frame(index));
        }

        Assert.That(history.Frames.Select(frame => frame.EndTimestamp), Is.EqualTo(new long[] { 3, 4 }));
    }

    [TestCase(0)]
    [TestCase(-5)]
    public void AlwaysKeepsTheLatestEvenWithAnInvalidLength(int length)
    {
        var history = new StateHistory(length, length);

        history.AddSample(DateTimeOffset.UnixEpoch, World, Trace, Roots(), Array.Empty<SystemTiming>());
        history.AddSample(DateTimeOffset.UnixEpoch.AddSeconds(1), World, Trace, Roots(), Array.Empty<SystemTiming>());
        history.AddFrame(Frame(1));
        history.AddFrame(Frame(2));

        Assert.That(history.Samples.Single().At, Is.EqualTo(DateTimeOffset.UnixEpoch.AddSeconds(1)));
        Assert.That(history.Frames.Single().EndTimestamp, Is.EqualTo(2));
    }

    [Test]
    public void SamplesTheWorldTheTraceAndEverySystemByName()
    {
        var history = new StateHistory(10, 10);
        var roots = Roots(Node("Group", SystemKind.Group, Node("A", SystemKind.System), Node("B", SystemKind.System)));

        history.AddSample(DateTimeOffset.UnixEpoch, World, Trace, roots, new[] { Timing("A", 4, 8, measured: 4, allocated: 400) });
        var sample = history.Samples.Single();

        Assert.That(sample.Parallelism, Is.EqualTo(2.5));
        Assert.That(sample.SystemMeans.Keys, Is.EquivalentTo(new[] { "A", "B" }));
        Assert.That(sample.SystemMeans["A"], Is.EqualTo(2));
        Assert.That(sample.SystemMeans["B"], Is.Zero);
        Assert.That(sample.SystemAllocations["A"], Is.EqualTo(100));
    }

    [Test]
    public void AddsUpTheDirectChildrenOfTheRootsAsWork()
    {
        var history = new StateHistory(10, 10);
        var roots = Roots(
            Node("Update", SystemKind.Group, Node("Inner", SystemKind.Group, Node("A", SystemKind.System)), Node("B", SystemKind.System)),
            Node("Draw", SystemKind.Group, Node("C", SystemKind.System)));
        var timings = new[] { Timing("A", 1, 1), Timing("B", 1, 2), Timing("C", 1, 4), Timing("Inner", 1, 100) };

        history.AddSample(DateTimeOffset.UnixEpoch, World, Trace, roots, timings);

        Assert.That(history.Samples.Single().SystemMs, Is.EqualTo(106), "the inner group counts as one child, the systems inside of it are not added a second time");
    }

    [Test]
    public void MeansOnlyCountTheRunsSinceTheLastAdvance()
    {
        var means = new RecentMeans();

        var first = means.Advance(new[] { Timing("A", 2, 10) });
        var second = means.Advance(new[] { Timing("A", 6, 30) });

        Assert.That(first.UpdateMs["A"], Is.EqualTo(5));
        Assert.That(second.UpdateMs["A"], Is.EqualTo(5), "(30 - 10) ms over 4 new runs");
    }

    [Test]
    public void ASystemThatDidNotRunHasNoMean()
    {
        var means = new RecentMeans();
        means.Advance(new[] { Timing("A", 2, 10, measured: 2, allocated: 200) });

        var idle = means.Advance(new[] { Timing("A", 2, 10, measured: 2, allocated: 200) });

        Assert.That(idle.UpdateMs, Is.Empty);
        Assert.That(idle.AllocatedBytes, Is.Empty);
    }

    [Test]
    public void AllocationsAreAveragedOverTheMeasuredRunsOnly()
    {
        var means = new RecentMeans();

        var result = means.Advance(new[] { Timing("A", 10, 10, measured: 4, allocated: 800) });

        Assert.That(result.AllocatedBytes["A"], Is.EqualTo(200));
    }

    [Test]
    public void SystemsWithTheSameNameCountAsOne()
    {
        var means = new RecentMeans();

        var result = means.Advance(new[] { Timing("A", 2, 4), Timing("A", 2, 8) });

        Assert.That(result.UpdateMs["A"], Is.EqualTo(3), "12 ms over 4 runs");
    }

    [Test]
    public void OnlyTheUpdatePhaseCounts()
    {
        var means = new RecentMeans();

        var result = means.Advance(new[] { Timing("A", 2, 4, SystemPhase.BeforeUpdate), Timing("A", 2, 8, SystemPhase.AfterUpdate) });

        Assert.That(result.UpdateMs, Is.Empty);
    }

    private static SystemNode[] Roots(params SystemNode[] roots)
    {
        return roots;
    }

    private static SystemNode Node(string name, SystemKind kind, params SystemNode[] children)
    {
        return new SystemNode(name, typeof(object), kind, true, null, false, Array.Empty<SystemWait>(), children);
    }

    private static SystemTiming Timing(string name, long count, double totalMs, SystemPhase phase = SystemPhase.Update, long measured = 0, long allocated = 0)
    {
        var total = TimeSpan.FromMilliseconds(totalMs);
        return new SystemTiming(name, typeof(object), phase, count, total, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, new RunStatistics(measured, allocated, 0, 0, 0, 0));
    }

    private static FrameSample Frame(long endTimestamp)
    {
        return new FrameSample(endTimestamp, DateTimeOffset.UnixEpoch, TimeSpan.Zero, Array.Empty<TimeSpan>());
    }
}
