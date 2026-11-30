using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Analysis.Rules;
using NUnit.Framework;
using static Arch.Extended.Inspector.Tests.SnapshotFactory;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class WorldChurnTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly ComponentInfo Position = Component(typeof(Position), 8);
    private static readonly ComponentInfo Velocity = Component(typeof(Velocity), 8);

    [Test]
    public void SubtractsTheVersionsPerArchetype()
    {
        var before = SnapshotAt(Start, 16_384, Archetype(new[] { Position }, 10, 100, version: 100), Archetype(new[] { Position, Velocity }, 10, 100, version: 50));
        var after = SnapshotAt(Start.AddSeconds(2), 16_384, Archetype(new[] { Position }, 10, 100, version: 400), Archetype(new[] { Position, Velocity }, 10, 100, version: 50));

        var churn = WorldChurn.Between(before, after)!;

        Assert.That(churn.Changes, Is.EqualTo(300));
        Assert.That(churn.ChangesPerSecond, Is.EqualTo(150));
        Assert.That(churn.Archetypes, Has.Count.EqualTo(1));
        Assert.That(churn.Archetypes[0].Label, Is.EqualTo(nameof(Tests.Position)));
        Assert.That(churn.Archetypes[0].ChangesPerSecond, Is.EqualTo(150));
    }

    [Test]
    public void CountsNewArchetypesCompletely()
    {
        var before = SnapshotAt(Start, 16_384);
        var after = SnapshotAt(Start.AddSeconds(1), 16_384, Archetype(new[] { Position }, 10, 100, version: 25));

        Assert.That(WorldChurn.Between(before, after)!.Changes, Is.EqualTo(25));
    }

    [Test]
    public void CountsRecreatedArchetypesCompletely()
    {
        var before = SnapshotAt(Start, 16_384, Archetype(new[] { Position }, 10, 100, version: 500));
        var after = SnapshotAt(Start.AddSeconds(1), 16_384, Archetype(new[] { Position }, 10, 100, version: 20));

        Assert.That(WorldChurn.Between(before, after)!.Changes, Is.EqualTo(20));
    }

    [Test]
    public void OrdersTheBusiestArchetypeFirst()
    {
        var before = SnapshotAt(Start, 16_384, Archetype(new[] { Position }, 1, 1), Archetype(new[] { Velocity }, 1, 1));
        var after = SnapshotAt(Start.AddSeconds(1), 16_384, Archetype(new[] { Position }, 1, 1, version: 5), Archetype(new[] { Velocity }, 1, 1, version: 50));

        var churn = WorldChurn.Between(before, after)!;

        Assert.That(churn.Archetypes.Select(archetype => archetype.Label), Is.EqualTo(new[] { nameof(Tests.Velocity), nameof(Tests.Position) }));
    }

    [Test]
    public void ReturnsNullIfNoTimePassed()
    {
        var snapshot = SnapshotAt(Start, 16_384);

        Assert.That(WorldChurn.Between(snapshot, snapshot), Is.Null);
    }
}

[TestFixture]
internal sealed class ChunkAndChurnRuleTests
{
    private static readonly ComponentInfo Position = Component(typeof(Position), 8);
    private static readonly ComponentInfo Big = Component(typeof(Big), 72);

    private readonly AdvisorOptions _options = new();

    [Test]
    public void ChunkSizeRuleWarnsIfChunksExceedL1()
    {
        var snapshot = SnapshotAt(DateTimeOffset.UnixEpoch, 64 * 1024, Archetype(new[] { Position }, 10, 100, chunkSizeBytes: 64 * 1024));

        var finding = new ChunkSizeRule(_options).Evaluate(new AdvisorContext(snapshot)).Single();

        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Warning));
        Assert.That(finding.Message, Does.Contain("L1"));
    }

    [Test]
    public void ChunkSizeRuleReportsArchetypesWithGrownChunks()
    {
        var snapshot = SnapshotAt(
            DateTimeOffset.UnixEpoch,
            16_384,
            Archetype(new[] { Position }, 10, 100, chunkSizeBytes: 16_384),
            Archetype(new[] { Big }, 10, 100, chunkSizeBytes: 32_768));

        var finding = new ChunkSizeRule(_options).Evaluate(new AdvisorContext(snapshot)).Single();

        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(finding.Message, Does.StartWith("1 archetype had"));
        Assert.That(finding.Message, Does.Contain(nameof(Big)));
    }

    [Test]
    public void ChunkSizeRuleIsQuietForRegularChunks()
    {
        var snapshot = SnapshotAt(DateTimeOffset.UnixEpoch, 16_384, Archetype(new[] { Position }, 10, 100, chunkSizeBytes: 16_384));

        Assert.That(new ChunkSizeRule(_options).Evaluate(new AdvisorContext(snapshot)), Is.Empty);
    }

    [Test]
    public void ChunkSizeRuleIgnoresUnknownChunkSizes()
    {
        var snapshot = Snapshot(Archetype(new[] { Position }, 10, 100));

        Assert.That(new ChunkSizeRule(_options).Evaluate(new AdvisorContext(snapshot)), Is.Empty);
    }

    [TestCase(5_000d, null)]
    [TestCase(10_000d, FindingSeverity.Info)]
    [TestCase(99_999d, FindingSeverity.Info)]
    [TestCase(100_000d, FindingSeverity.Warning)]
    public void ChurnRuleEscalatesWithTheRate(double changesPerSecond, FindingSeverity? expected)
    {
        var churn = new WorldChurn(TimeSpan.FromSeconds(1), (long)changesPerSecond, changesPerSecond, new[] { new ArchetypeChurn("Position", (long)changesPerSecond, changesPerSecond) });

        var findings = new StructuralChurnRule(_options).Evaluate(new AdvisorContext(Snapshot(), churn)).ToArray();

        if (expected is null)
        {
            Assert.That(findings, Is.Empty);
            return;
        }

        Assert.That(findings.Single().Severity, Is.EqualTo(expected));
        Assert.That(findings.Single().Message, Does.Contain("[Position]"));
    }

    [Test]
    public void ChurnRuleNeedsAChurn()
    {
        Assert.That(new StructuralChurnRule(_options).Evaluate(new AdvisorContext(Snapshot())), Is.Empty);
    }
}
