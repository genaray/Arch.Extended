using Arch.Core;
using Arch.Extended.Inspector.Monitoring;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class WorldMonitorTests
{
    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void HasNoReportBeforeTheFirstRefresh()
    {
        Assert.That(new WorldMonitor(_world).Latest, Is.Null);
    }

    [Test]
    public void RefreshPublishesTheReport()
    {
        _world.Create(new Position());
        var monitor = new WorldMonitor(_world);

        var report = monitor.Refresh();

        Assert.That(monitor.Latest, Is.SameAs(report));
        Assert.That(report.Snapshot.EntityCount, Is.EqualTo(1));
    }

    [Test]
    public void ReportsTheChurnBetweenTwoRefreshes()
    {
        var monitor = new WorldMonitor(_world);
        _world.Create(new Position());

        var first = monitor.Refresh();
        Thread.Sleep(20);
        for (var index = 0; index < 5; index++)
        {
            _world.Create(new Position());
        }

        var second = monitor.Refresh();

        Assert.That(first.Churn, Is.Null);
        Assert.That(second.Churn, Is.Not.Null);
        Assert.That(second.Churn!.Changes, Is.EqualTo(5));
        Assert.That(second.Churn.ChangesPerSecond, Is.GreaterThan(0));
    }

    [Test]
    public void RefreshIfDueWaitsForTheInterval()
    {
        var monitor = new WorldMonitor(_world, TimeSpan.FromHours(1));

        Assert.That(monitor.RefreshIfDue(), Is.True);
        Assert.That(monitor.RefreshIfDue(), Is.False);
    }

    [Test]
    public void RefreshIfDueRefreshesEveryTimeWithoutInterval()
    {
        var monitor = new WorldMonitor(_world, TimeSpan.Zero);

        Assert.That(monitor.RefreshIfDue(), Is.True);
        Assert.That(monitor.RefreshIfDue(), Is.True);
    }
}

[TestFixture]
internal sealed class WorldMetricsTests
{
    private World _world = null!;
    private WorldMonitor _monitor = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
        _monitor = new WorldMonitor(_world);
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void PublishesNothingBeforeTheFirstRefresh()
    {
        using var metrics = new WorldMetrics(_monitor);

        Assert.That(Collect(), Is.Empty);
    }

    [Test]
    public void PublishesTheWorldTotals()
    {
        for (var index = 0; index < 10; index++)
        {
            _world.Create(new Position(), new Velocity());
        }

        _monitor.Refresh();
        using var metrics = new WorldMetrics(_monitor);

        var measurements = Collect();

        Assert.That(Single(measurements, "arch.world.entities"), Is.EqualTo(10));
        Assert.That(Single(measurements, "arch.world.archetypes"), Is.EqualTo(1));
        Assert.That(Single(measurements, "arch.world.memory.used"), Is.EqualTo(_monitor.Latest!.Snapshot.UsedBytes));
        Assert.That(Single(measurements, "arch.world.memory.allocated"), Is.EqualTo(_monitor.Latest.Snapshot.AllocatedBytes));
        Assert.That(measurements.Where(m => m.Name == "arch.world.entities").Single().Tags["arch.world.id"], Is.EqualTo(_world.Id));
    }

    [Test]
    public void PublishesChunkSizeAndStructuralChanges()
    {
        _world.Create(new Position());
        _monitor.Refresh();
        Thread.Sleep(20);
        _world.Create(new Position());
        _monitor.Refresh();
        using var metrics = new WorldMetrics(_monitor);

        var measurements = Collect();

        Assert.That(Single(measurements, "arch.world.chunk.size"), Is.EqualTo(_world.BaseChunkSize));
        Assert.That(Single(measurements, "arch.world.structural_changes"), Is.EqualTo(2));
        Assert.That(measurements.Any(m => m.Name == "arch.world.structural_changes.rate"), Is.True);
    }

    [Test]
    public void PublishesFindingsBySeverity()
    {
        _world.Create(new Big());
        _monitor.Refresh();
        using var metrics = new WorldMetrics(_monitor);

        var findings = Collect().Where(m => m.Name == "arch.advisor.findings").ToDictionary(m => (string)m.Tags["severity"]!, m => m.Value);

        Assert.That(findings.Keys, Is.EquivalentTo(new[] { "info", "warning" }));
        Assert.That(findings["warning"], Is.EqualTo(1));
    }

    [Test]
    public void LimitsTheSeriesOfArchetypesAndComponents()
    {
        _world.Create(new Position());
        _world.Create(new Position(), new Velocity());
        _world.Create(new Position(), new Velocity(), new Big());
        _monitor.Refresh();
        using var metrics = new WorldMetrics(_monitor, new WorldMetricsOptions { MaxArchetypeSeries = 2, MaxComponentSeries = 1 });

        var measurements = Collect();

        Assert.That(measurements.Count(m => m.Name == "arch.archetype.entities"), Is.EqualTo(2));
        Assert.That(measurements.Count(m => m.Name == "arch.component.entities"), Is.EqualTo(1));
    }

    [Test]
    public void CanDisableTheSeries()
    {
        _world.Create(new Position());
        _monitor.Refresh();
        using var metrics = new WorldMetrics(_monitor, new WorldMetricsOptions { MaxArchetypeSeries = 0, MaxComponentSeries = 0 });

        var names = Collect().Select(m => m.Name).Distinct().ToArray();

        Assert.That(names, Does.Not.Contain("arch.archetype.entities"));
        Assert.That(names, Does.Not.Contain("arch.component.entities"));
        Assert.That(names, Does.Contain("arch.world.entities"));
    }

    private static double Single(IReadOnlyList<Recorded> measurements, string name)
    {
        return measurements.Single(measurement => measurement.Name == name).Value;
    }

    private List<Recorded> Collect()
    {
        return MetricsCollector.Collect()
            .Where(measurement => measurement.Tags.TryGetValue("arch.world.id", out var id) && Equals(id, _world.Id))
            .ToList();
    }
}
