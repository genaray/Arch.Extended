using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Tracing;
using NUnit.Framework;
using Schedulers;
using Schedulers.Idle;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class TraceMonitorTests
{
    [Test]
    public void HasNoAnalysisBeforeTheFirstRefresh()
    {
        Assert.That(new TraceMonitor(new ExecutionTrace()).Latest, Is.Null);
    }

    [Test]
    public void AnalyzesTheLastWindowOnly()
    {
        var trace = new ExecutionTrace();
        var monitor = new TraceMonitor(trace, TimeSpan.FromSeconds(1));
        var now = ExecutionTrace.GetTimestamp();
        var frequency = System.Diagnostics.Stopwatch.Frequency;
        trace.Record("ancient", now - 10 * frequency, now - 9 * frequency);
        trace.Record("recent", now - frequency / 10, now - frequency / 20);

        var analysis = monitor.Refresh();

        Assert.That(monitor.Latest, Is.SameAs(analysis));
        Assert.That(analysis.Threads.Single().EventCount, Is.EqualTo(1));
        Assert.That(analysis.Threads.Single().Busy, Is.EqualTo(TimeSpan.FromMilliseconds(50)).Within(TimeSpan.FromMilliseconds(1)));
        Assert.That(analysis.Window, Is.EqualTo(TimeSpan.FromSeconds(1)).Within(TimeSpan.FromMilliseconds(1)));
    }

    [Test]
    public void PublishesTheSpansTheAnalysisIsMadeOf()
    {
        var trace = new ExecutionTrace();
        var monitor = new TraceMonitor(trace, TimeSpan.FromSeconds(1));
        var now = ExecutionTrace.GetTimestamp();
        trace.Record("recent", now - 1000, now - 500);

        monitor.Refresh();
        var report = monitor.LatestReport!;

        Assert.That(report.Events.Select(e => e.Name), Is.EqualTo(new[] { "recent" }));
        Assert.That(report.Analysis, Is.SameAs(monitor.Latest));
        Assert.That(report.WindowEnd, Is.GreaterThan(report.WindowStart));
    }

    [Test]
    public void RejectsAnInvalidWindow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new TraceMonitor(new ExecutionTrace(), TimeSpan.Zero));
    }
}

[TestFixture]
internal sealed class TraceMetricsTests
{
    private ExecutionTrace _trace = null!;
    private TraceMonitor _monitor = null!;

    [SetUp]
    public void SetUp()
    {
        _trace = new ExecutionTrace();
        _monitor = new TraceMonitor(_trace);
    }

    [Test]
    public void PublishesNothingBeforeTheFirstRefresh()
    {
        using var metrics = new TraceMetrics(_monitor);

        Assert.That(MetricsCollector.Collect().Where(m => m.Name.StartsWith("arch.trace")), Is.Empty);
    }

    [Test]
    public void PublishesParallelismAndUtilization()
    {
        var now = ExecutionTrace.GetTimestamp();
        var frequency = System.Diagnostics.Stopwatch.Frequency;
        _trace.Record("work", now - frequency / 2, now);
        _monitor.Refresh();
        using var metrics = new TraceMetrics(_monitor);

        var measurements = MetricsCollector.Collect();

        Assert.That(measurements.Single(m => m.Name == "arch.trace.parallelism").Value, Is.EqualTo(0.5).Within(0.05));
        Assert.That(measurements.Single(m => m.Name == "arch.trace.load_imbalance").Value, Is.EqualTo(1).Within(0.001));
        Assert.That(measurements.Single(m => m.Name == "arch.trace.thread.utilization").Value, Is.EqualTo(0.5).Within(0.05));
        Assert.That(measurements.Single(m => m.Name == "arch.trace.core.utilization").Tags["core"], Is.Not.Null);
    }

    [Test]
    public void LimitsTheSeries()
    {
        var now = ExecutionTrace.GetTimestamp();
        var threads = Enumerable.Range(0, 3).Select(_ => new Thread(() => _trace.Record("work", now - 1000, now))).ToArray();
        foreach (var thread in threads)
        {
            thread.Start();
            thread.Join();
        }

        _monitor.Refresh();
        using var metrics = new TraceMetrics(_monitor, maxSeries: 2);

        var measurements = MetricsCollector.Collect();

        Assert.That(measurements.Count(m => m.Name == "arch.trace.thread.utilization"), Is.EqualTo(2));
    }

    [Test]
    public void PublishesTheThreadCountOfTheScheduler()
    {
        using var scheduler = new JobScheduler(2, new FixedIdleSpinPolicy(TimeSpan.FromMilliseconds(1)));
        using var metrics = new TraceMetrics(_monitor, scheduler);

        var measurement = MetricsCollector.Collect().Single(m => m.Name == "arch.scheduler.threads");

        Assert.That(measurement.Value, Is.EqualTo(2));
    }
}
