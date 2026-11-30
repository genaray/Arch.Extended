using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Analysis.Rules;
using Arch.Extended.Inspector.Monitoring;
using NUnit.Framework;
using static Arch.Extended.Inspector.Tests.SnapshotFactory;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class ExcessChunksRuleTests
{
    private const int ChunkBytes = 16 * 1024;
    private const int EntitiesPerChunk = 372;

    private static ArchetypeSnapshot Chunks(Type component, int entities, int chunks)
    {
        var archetype = Archetype(new[] { Component(component, 8) }, entities, chunks * EntitiesPerChunk, chunks, chunkSizeBytes: ChunkBytes);
        return archetype with { EntitiesPerChunk = EntitiesPerChunk };
    }

    private static IReadOnlyList<Finding> Evaluate(params ArchetypeSnapshot[] archetypes)
    {
        return new ExcessChunksRule(new AdvisorOptions()).Evaluate(new AdvisorContext(Snapshot(archetypes))).ToArray();
    }

    [Test]
    public void ReportsChunksThatNoEntityNeedsAnymore()
    {
        var finding = Evaluate(Chunks(typeof(Position), 14_000, 162)).Single();

        Assert.That(finding.RuleId, Is.EqualTo("ARCH-EXCESS-CHUNKS"));
        Assert.That(finding.Message, Does.Contain("[Position] 124 spare of 162"));
        Assert.That(finding.Message, Does.Contain("1 archetype keeps"));
        Assert.That(finding.Suggestion, Does.Contain("TrimExcess"));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Warning), "124 chunks are about 1.9 MiB");
    }

    [Test]
    public void ASmallSurplusIsOnlyAHint()
    {
        var finding = Evaluate(Chunks(typeof(Position), 14_000, 42)).Single();

        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Info), "four spare chunks are 64 KiB");
    }

    [Test]
    public void LeavesArchetypesAloneThatUseTheirChunks()
    {
        Assert.That(Evaluate(Chunks(typeof(Position), 3_700, 10), Chunks(typeof(Velocity), 371, 1)), Is.Empty);
    }

    [Test]
    public void LeavesAloneASurplusThatIsOnlyOneChunk()
    {
        Assert.That(Evaluate(Chunks(typeof(Position), 3_000, 9)), Is.Empty, "eight chunks are needed, one is spare");
    }

    [Test]
    public void CountsAnArchetypeWithoutEntitiesByAllItsChunks()
    {
        Assert.That(Evaluate(Chunks(typeof(Position), 0, 6)).Single().Message, Does.Contain("6 spare of 6"));
    }

    [Test]
    public void IgnoresSnapshotsThatDoNotSayHowManyEntitiesFitIntoAChunk()
    {
        Assert.That(Evaluate(Archetype(new[] { Component(typeof(Position), 8) }, 10, 3720, 10, chunkSizeBytes: ChunkBytes)), Is.Empty);
    }
}

[TestFixture]
internal sealed class TinyArchetypesRuleTests
{
    private static ArchetypeSnapshot Tiny(int index, int entities)
    {
        var component = Component(typeof(Position), 8);
        var tag = Component(typeof(Tag), 1);
        return Archetype(new[] { component, tag with { Type = typeof(Tag), Id = index } }, entities, 372, chunkSizeBytes: 16 * 1024);
    }

    private static IReadOnlyList<Finding> Evaluate(params ArchetypeSnapshot[] archetypes)
    {
        return new TinyArchetypesRule(new AdvisorOptions()).Evaluate(new AdvisorContext(Snapshot(archetypes))).ToArray();
    }

    [Test]
    public void ReportsAWorldThatIsMostlyTinyArchetypes()
    {
        var archetypes = Enumerable.Range(0, 10).Select(index => Tiny(index, 3)).Append(Tiny(99, 5_000)).ToArray();

        var finding = Evaluate(archetypes).Single();

        Assert.That(finding.RuleId, Is.EqualTo("ARCH-TINY-ARCHETYPES"));
        Assert.That(finding.Message, Does.StartWith("10 of 11 archetypes hold fewer than 16 entities"));
        Assert.That(finding.Message, Does.Contain("160 KiB"));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Info));
    }

    [Test]
    public void LeavesAWorldAloneWithOnlyAFewTinyArchetypes()
    {
        Assert.That(Evaluate(Enumerable.Range(0, 7).Select(index => Tiny(index, 3)).ToArray()), Is.Empty, "seven are not many");
    }

    [Test]
    public void LeavesAWorldAloneInWhichTinyArchetypesAreTheMinority()
    {
        var archetypes = Enumerable.Range(0, 8).Select(index => Tiny(index, 3)).Concat(Enumerable.Range(100, 9).Select(index => Tiny(index, 500))).ToArray();

        Assert.That(Evaluate(archetypes), Is.Empty);
    }

    [Test]
    public void DoesNotCountArchetypesWithoutEntities()
    {
        var archetypes = Enumerable.Range(0, 10).Select(index => Tiny(index, 0)).ToArray();

        Assert.That(Evaluate(archetypes), Is.Empty);
    }
}

[TestFixture]
internal sealed class WorldChangesTests
{
    [Test]
    public void CountsEveryEntityThatIsCreatedDestroyedOrMoved()
    {
        using var world = World.Create();
        var before = WorldChanges.Count(world);

        var entity = world.Create(new Position());
        var created = WorldChanges.Count(world);
        world.Add(entity, new Velocity());
        var moved = WorldChanges.Count(world);
        world.Destroy(entity);
        var destroyed = WorldChanges.Count(world);

        Assert.That(created - before, Is.EqualTo(1));
        Assert.That(moved - created, Is.GreaterThanOrEqualTo(2), "it leaves one archetype and enters another");
        Assert.That(destroyed - moved, Is.EqualTo(1));
    }

    [Test]
    public void DoesNotChangeWhileNothingHappens()
    {
        using var world = World.Create();
        world.Create(new Position());
        var first = WorldChanges.Count(world);

        Assert.That(WorldChanges.Count(world), Is.EqualTo(first));
    }
}

[TestFixture]
internal sealed class GcSnapshotTests
{
    [Test]
    public void ReadsWhatTheCollectorDid()
    {
        var snapshot = GcSnapshot.Capture();

        Assert.That(snapshot.HeapBytes, Is.GreaterThan(0));
        Assert.That(snapshot.Gen0, Is.GreaterThanOrEqualTo(snapshot.Gen1));
        Assert.That(snapshot.Gen1, Is.GreaterThanOrEqualTo(snapshot.Gen2));
    }

    [Test]
    public void SeesACollectionThatRanInBetween()
    {
        var before = GcSnapshot.Capture();
        GC.Collect(2, GCCollectionMode.Forced, true);

        var activity = GcSnapshot.Capture().Since(before);

        Assert.That(activity.Gen2, Is.GreaterThanOrEqualTo(1));
        Assert.That(activity.Collections, Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void CountsEveryCollectionOnceForTheOldestGenerationItCleaned()
    {
        var before = new GcSnapshot(0, 10, 4, 1, TimeSpan.Zero);
        var after = new GcSnapshot(0, 17, 7, 2, TimeSpan.FromMilliseconds(5));

        var activity = after.Since(before);

        Assert.That(activity, Is.EqualTo(new GcActivity(4, 2, 1, TimeSpan.FromMilliseconds(5))));
        Assert.That(activity.Collections, Is.EqualTo(7), "seven collections happened, the counters add them up per generation");
    }

    [Test]
    public void ANewerSnapshotThatIsBehindDoesNotGoNegative()
    {
        var activity = new GcSnapshot(0, 1, 1, 1, TimeSpan.Zero).Since(new GcSnapshot(0, 5, 5, 5, TimeSpan.FromSeconds(1)));

        Assert.That(activity, Is.EqualTo(new GcActivity(0, 0, 0, TimeSpan.Zero)));
    }
}
