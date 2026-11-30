using Arch.Extended.Inspector.Cache;
using NUnit.Framework;
using static Arch.Extended.Inspector.Tests.SnapshotFactory;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class CacheTopologyTests
{
    private readonly CacheTopology _topology = new(100, 1000, 10000);

    [TestCase(0, CacheLevel.L1)]
    [TestCase(100, CacheLevel.L1)]
    [TestCase(101, CacheLevel.L2)]
    [TestCase(1000, CacheLevel.L2)]
    [TestCase(1001, CacheLevel.L3)]
    [TestCase(10000, CacheLevel.L3)]
    [TestCase(10001, CacheLevel.Memory)]
    public void FitsIntoTheSmallestLevel(long bytes, CacheLevel expected)
    {
        Assert.That(_topology.Fit(bytes), Is.EqualTo(expected));
    }

    [TestCase(0L, 10L, 10L)]
    [TestCase(10L, 5L, 10L)]
    [TestCase(10L, 20L, 15L)]
    public void RejectsInvalidSizes(long l1, long l2, long l3)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = new CacheTopology(l1, l2, l3));
    }
}

[TestFixture]
internal sealed class QueryMemoryEstimatorTests
{
    private static readonly ComponentInfo Position = Component(typeof(Position), 8);
    private static readonly ComponentInfo Velocity = Component(typeof(Velocity), 8);

    private readonly QueryMemoryEstimator _estimator = new(new CacheTopology(32_768, 1_048_576, 33_554_432));

    [Test]
    public void CountsOnlyTheAccessedComponents()
    {
        var snapshot = Snapshot(Archetype(new[] { Position, Velocity }, 1000, 1000), Archetype(new[] { Position }, 500, 500));
        var filter = new ComponentFilter(all: new[] { typeof(Position) });

        var estimate = _estimator.Estimate(snapshot, filter, new[] { typeof(Position) });

        Assert.That(estimate.MatchedArchetypeCount, Is.EqualTo(2));
        Assert.That(estimate.MatchedEntityCount, Is.EqualTo(1500));
        Assert.That(estimate.TotalBytes, Is.EqualTo(1500 * 8));
        Assert.That(estimate.BytesPerEntity, Is.EqualTo(8));
        Assert.That(estimate.Level, Is.EqualTo(CacheLevel.L1));
    }

    [Test]
    public void SumsTheAccessedComponentsOfEveryArchetype()
    {
        var snapshot = Snapshot(Archetype(new[] { Position, Velocity }, 1000, 1000), Archetype(new[] { Position }, 500, 500));
        var filter = new ComponentFilter(all: new[] { typeof(Position) });

        var estimate = _estimator.Estimate(snapshot, filter, new[] { typeof(Position), typeof(Velocity) });

        Assert.That(estimate.TotalBytes, Is.EqualTo(1000 * 16 + 500 * 8));
    }

    [Test]
    public void IgnoresArchetypesTheFilterRejectsAndEmptyOnes()
    {
        var snapshot = Snapshot(Archetype(new[] { Position, Velocity }, 1000, 1000), Archetype(new[] { Position }, 0, 585));
        var filter = new ComponentFilter(all: new[] { typeof(Position) }, none: new[] { typeof(Velocity) });

        var estimate = _estimator.Estimate(snapshot, filter, new[] { typeof(Position) });

        Assert.That(estimate.MatchedArchetypeCount, Is.Zero);
        Assert.That(estimate.TotalBytes, Is.Zero);
        Assert.That(estimate.BytesPerEntity, Is.Zero);
    }

    [Test]
    public void ReportsMemoryIfTheWorkingSetExceedsAllCaches()
    {
        var snapshot = Snapshot(Archetype(new[] { Position }, 10_000_000, 10_000_000));

        var estimate = _estimator.Estimate(snapshot, new ComponentFilter(), new[] { typeof(Position) });

        Assert.That(estimate.TotalBytes, Is.EqualTo(80_000_000));
        Assert.That(estimate.Level, Is.EqualTo(CacheLevel.Memory));
    }
}
