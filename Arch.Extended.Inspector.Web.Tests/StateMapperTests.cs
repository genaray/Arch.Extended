using System.Text.Json;
using System.Diagnostics;
using Arch.Extended.Inspector.Systems;
using Arch.Extended.Inspector.Tracing;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Web.Tests;

[TestFixture]
internal sealed class StateMapperTests
{
    private TestWorld _game = null!;

    [SetUp]
    public void SetUp()
    {
        _game = new TestWorld();
    }

    [TearDown]
    public void TearDown()
    {
        _game.Dispose();
    }

    [Test]
    public void MapsTheWorld()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        Assert.That(dto.Ready, Is.True);
        Assert.That(dto.World.Entities, Is.EqualTo(301));
        Assert.That(dto.World.Archetypes, Is.EqualTo(2));
        Assert.That(dto.World.AllocatedBytes, Is.GreaterThan(0));
        Assert.That(dto.World.ChunkSizeBytes, Is.GreaterThan(0));

        var archetype = dto.World.ArchetypeList.Single(item => item.Entities == 300);
        Assert.That(archetype.Components, Is.EquivalentTo(new[] { nameof(Position), nameof(Velocity) }));
        Assert.That(archetype.FillRatio, Is.InRange(0d, 1d));
        Assert.That(archetype.ComponentTypes, Is.EquivalentTo(new[] { typeof(Position).FullName, typeof(Velocity).FullName }), "full names let the dashboard filter entities by them");

        var named = dto.World.ComponentList.Single(item => item.Name == nameof(Named));
        Assert.That(named.ContainsReferences, Is.True);
        Assert.That(named.FullName, Does.EndWith(nameof(Named)));
    }

    [Test]
    public void MapsHowFullEveryChunkIs()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var archetype = dto.World.ArchetypeList.Single(item => item.Entities == 300);

        Assert.That(archetype.ChunkEntities, Has.Count.EqualTo(archetype.Chunks));
        Assert.That(archetype.ChunkEntities.Sum(), Is.EqualTo(300));
        Assert.That(archetype.ChunkEntities, Is.All.LessThanOrEqualTo(archetype.EntitiesPerChunk));
    }

    [Test]
    public void DescribesOnlyTheFirstChunksOfAnArchetypeWithHugeAmountsOfThem()
    {
        var state = _game.RunFramesAndCapture();
        var huge = state.World.Snapshot.Archetypes[0] with { ChunkEntityCounts = new int[StateMapper.MaxChunksPerArchetype + 10] };
        var original = state.World.Snapshot;
        var snapshot = new WorldSnapshot(original.WorldId, original.CapturedAt, original.Archetypes.Skip(1).Prepend(huge).ToArray(), original.Components, original.BaseChunkSizeBytes);

        var dto = StateMapper.Map(state with { World = state.World with { Snapshot = snapshot } }, 1000);

        Assert.That(dto.World.ArchetypeList.Max(item => item.ChunkEntities.Count), Is.EqualTo(StateMapper.MaxChunksPerArchetype));
    }

    [Test]
    public void MapsHowTheComponentsAreLaidOutInMemory()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var position = dto.World.ComponentList.Single(item => item.Name == nameof(Position)).Layout!;
        Assert.That(position.Size, Is.EqualTo(8));
        Assert.That(position.PaddingBytes, Is.Zero);
        Assert.That(position.FitsCacheLines, Is.True);
        Assert.That(position.ElementsPerCacheLine, Is.EqualTo(8));
        Assert.That(position.Fields.Select(field => (field.Name, field.Offset, field.Size)), Is.EqualTo(new[] { ("X", 0, 4), ("Y", 4, 4) }));
        Assert.That(position.Gaps, Is.Empty);
    }

    [Test]
    public void MapsReferencesAndGapsOfAComponent()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var named = dto.World.ComponentList.Single(item => item.Name == nameof(Named)).Layout!;
        Assert.That(named.Fields.Single().IsReference, Is.True);
        Assert.That(named.Fields.Single().Inner, Is.Null);
    }

    [Test]
    public void MapsTheSystemsAndTheirAccess()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var root = dto.Systems.Roots.Single();
        Assert.That(root.Name, Is.EqualTo("Update"));
        Assert.That(root.Kind, Is.EqualTo("Group"));

        var move = root.Children.Single(child => child.Name == nameof(MoveSystem));
        Assert.That(move.Declared, Is.True);
        Assert.That(move.Writes, Is.EqualTo(new[] { nameof(Position) }));
        Assert.That(move.Reads, Is.EqualTo(new[] { nameof(Velocity) }));
        Assert.That(root.Children.Single(child => child.Name == nameof(LegacySystem)).Declared, Is.False);
        Assert.That(root.Children.SelectMany(child => child.WaitsFor), Is.Empty, "a plain group has no plan");

        var timing = dto.Systems.Timings.Single(item => item.Name == nameof(MoveSystem) && item.Phase == "Update");
        Assert.That(timing.Count, Is.EqualTo(5));
        Assert.That(timing.MeanMs, Is.GreaterThan(0));
        Assert.That(dto.Systems.Insights.Single().Name, Is.EqualTo(nameof(MoveSystem)));
    }

    [Test]
    public void MapsWhatTheSystemsOfAParallelGroupWaitFor()
    {
        var state = _game.RunFramesAndCapture();
        var parallel = new ParallelGroup<float>("Parallel", new MoveSystem(_game.World), new MoveSystem(_game.World), new LegacySystem(_game.World));

        var dto = StateMapper.Map(state with { Systems = state.Systems with { Roots = new[] { SystemTree.Describe(parallel) } } }, 1000);

        var children = dto.Systems.Roots.Single().Children;
        Assert.That(children[0].WaitsFor, Is.Empty);
        Assert.That(children[1].WaitsFor, Is.EqualTo(new[] { new SystemWaitDto(0, "Conflict") }), "the index tells the first of two systems of the same type");
        Assert.That(children[2].WaitsFor, Is.EqualTo(new[] { new SystemWaitDto(0, "Barrier"), new SystemWaitDto(1, "Barrier") }));
        Assert.That(children.Select(child => child.BlocksParallelism), Is.EqualTo(new[] { false, false, true }));
    }

    [Test]
    public void MapsWhatTheSystemsAllocated()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var allocation = dto.Systems.Timings.Single(item => item.Name == nameof(MoveSystem) && item.Phase == "Update").Allocation!;
        Assert.That(allocation.Runs, Is.EqualTo(5));
        Assert.That(allocation.MeanBytes, Is.GreaterThanOrEqualTo(0));
        Assert.That(allocation.MaxBytes, Is.GreaterThanOrEqualTo(allocation.LastBytes));
        Assert.That(dto.History.SystemAllocations.Select(series => series.Name), Does.Contain(nameof(MoveSystem)));
        Assert.That(dto.History.SystemAllocations.Select(series => series.Values.Count), Is.All.EqualTo(dto.History.Times.Count));
    }

    [Test]
    public void LeavesOutAllocationsOfSystemsThatWereNotMeasured()
    {
        var state = _game.RunFramesAndCapture();
        var unmeasured = state.Systems.Timings.Select(timing => timing with { Runs = RunStatistics.None }).ToArray();

        var dto = StateMapper.Map(state with { Systems = state.Systems with { Timings = unmeasured } }, 1000);

        Assert.That(dto.Systems.Timings.Select(timing => timing.Allocation), Is.All.Null);
    }

    [Test]
    public void MapsHowManyEntitiesASystemChanged()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        var changes = dto.Systems.Timings.Single(item => item.Name == nameof(MoveSystem) && item.Phase == "Update").Changes!;
        Assert.That(changes.MeanPerRun, Is.Zero);
        Assert.That(changes.Total, Is.Zero);
    }

    [Test]
    public void LeavesOutChangesOfSystemsThatWereNotMeasured()
    {
        var state = _game.RunFramesAndCapture();
        var unmeasured = state.Systems.Timings.Select(timing => timing with { Runs = RunStatistics.None }).ToArray();

        var dto = StateMapper.Map(state with { Systems = state.Systems with { Timings = unmeasured } }, 1000);

        Assert.That(dto.Systems.Timings.Select(timing => timing.Changes), Is.All.Null);
    }

    [Test]
    public void MapsWhatTheGarbageCollectorDidAsColumnsOfTheHistory()
    {
        _game.RunFramesAndCapture();
        GC.Collect(2, GCCollectionMode.Forced, true);
        var history = StateMapper.Map(_game.RunFramesAndCapture(), 1000).History;

        Assert.That(history.HeapBytes, Has.Count.EqualTo(history.Times.Count));
        Assert.That(history.GcCollections, Has.Count.EqualTo(history.Times.Count));
        Assert.That(history.GcPauseMs, Has.Count.EqualTo(history.Times.Count));
        Assert.That(history.HeapBytes, Is.All.GreaterThan(0));
        Assert.That(history.GcCollections.Sum(sample => sample.Gen2), Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    public void MapsTheFramesAsColumnsWithOneSeriesForEverySystem()
    {
        var frames = StateMapper.Map(_game.RunTickedFramesAndCapture(6), 1000).Frames;

        Assert.That(frames.Times, Has.Count.EqualTo(6));
        Assert.That(frames.IntervalMs, Has.Count.EqualTo(6));
        Assert.That(frames.StartUs, Has.Count.EqualTo(6));
        Assert.That(frames.IntervalMs, Is.All.GreaterThan(0));
        Assert.That(frames.Systems.Select(series => series.Name), Is.EquivalentTo(new[] { nameof(MoveSystem), nameof(LegacySystem) }));
        Assert.That(frames.Systems.Single(series => series.Name == nameof(MoveSystem)).Values, Is.All.GreaterThan(0), "it sleeps a millisecond");
        Assert.That(frames.Systems.Select(series => series.Values.Count), Is.All.EqualTo(6));
    }

    [Test]
    public void PlacesFramesInTheTraceAsFarAsItReaches()
    {
        var state = _game.RunTickedFramesAndCapture(4);
        var inside = new FrameSample(state.Trace.WindowStart + Stopwatch.Frequency / 100 + Stopwatch.Frequency / 60, DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1.0 / 60), new[] { TimeSpan.Zero });
        var before = inside with { EndTimestamp = state.Trace.WindowStart };
        var report = new FrameReport(new[] { "A" }, new[] { inside, before });

        var frames = StateMapper.Map(state with { Frames = report }, 1000).Frames;

        Assert.That(frames.StartUs[0]!.Value, Is.EqualTo(10_000d).Within(5), "it began 10 ms after the window did");
        Assert.That(frames.StartUs[1], Is.Null, "it began before the window");
    }

    [Test]
    public void AddsUpTheSystemsThatTookLeastAsOneSeries()
    {
        var state = _game.RunTickedFramesAndCapture(2);
        var names = Enumerable.Range(0, 12).Select(index => $"S{index}").ToArray();
        var times = Enumerable.Range(0, 12).Select(index => TimeSpan.FromMilliseconds(index + 1)).ToArray();
        var report = new FrameReport(names, new[] { new FrameSample(1, DateTimeOffset.UtcNow, TimeSpan.FromMilliseconds(30), times) });

        var series = StateMapper.Map(state with { Frames = report }, 1000).Frames.Systems;

        Assert.That(series, Has.Count.EqualTo(9));
        Assert.That(series.Take(8).Select(item => item.Name), Is.EqualTo(new[] { "S11", "S10", "S9", "S8", "S7", "S6", "S5", "S4" }));
        Assert.That(series[8].Name, Is.EqualTo("Other systems"));
        Assert.That(series[8].Values.Single(), Is.EqualTo(1 + 2 + 3 + 4), "S0 to S3 together");
    }

    [Test]
    public void MapsAWorldWithoutFramesAsEmptyColumns()
    {
        var frames = StateMapper.Map(_game.RunFramesAndCapture(), 1000).Frames;

        Assert.That(frames.Times, Is.Empty);
        Assert.That(frames.Systems, Is.Empty);
    }

    [Test]
    public void MapsSpikesAndPlacesThemInTheTrace()
    {
        var state = _game.RunFramesAndCapture();
        var duration = TimeSpan.FromMilliseconds(12);
        var durationTicks = (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var inside = Spike(state.Trace.WindowStart + durationTicks + Stopwatch.Frequency / 100, duration, new RunMeasurement(4096, 0, 0, 1));
        var before = Spike(state.Trace.WindowStart, duration, null);

        var spikes = StateMapper.Map(state with { Systems = state.Systems with { Spikes = new[] { inside, before } } }, 1000).Systems.Spikes;

        Assert.That(spikes[0].Name, Is.EqualTo(nameof(MoveSystem)));
        Assert.That(spikes[0].DurationMs, Is.EqualTo(12).Within(0.01));
        Assert.That(spikes[0].TypicalMs, Is.EqualTo(2).Within(0.01));
        Assert.That(spikes[0].Factor, Is.EqualTo(6).Within(0.01));
        Assert.That(spikes[0].StartUs, Is.EqualTo(10_000).Within(5), "the run began 10 ms after the window did");
        Assert.That(spikes[0].AllocatedBytes, Is.EqualTo(4096));
        Assert.That(spikes[0].CollectionGeneration, Is.EqualTo(2));
        Assert.That(spikes[1].StartUs, Is.Null, "the run began before the window");
        Assert.That(spikes[1].AllocatedBytes, Is.Null);
        Assert.That(spikes[1].CollectionGeneration, Is.EqualTo(-1), "unknown is not the same as no collection, both show nothing");
    }

    [TestCase(0, 0, 0, -1)]
    [TestCase(1, 0, 0, 0)]
    [TestCase(1, 1, 0, 1)]
    [TestCase(1, 1, 1, 2)]
    public void NamesTheOldestCollectionThatRanDuringASpike(int gen0, int gen1, int gen2, int expected)
    {
        var state = _game.RunFramesAndCapture();
        var spike = Spike(state.Trace.WindowEnd, TimeSpan.FromMilliseconds(5), new RunMeasurement(0, gen0, gen1, gen2));

        var dto = StateMapper.Map(state with { Systems = state.Systems with { Spikes = new[] { spike } } }, 1000);

        Assert.That(dto.Systems.Spikes.Single().CollectionGeneration, Is.EqualTo(expected));
    }

    private static SystemSpike Spike(long timestamp, TimeSpan duration, RunMeasurement? measurement)
    {
        return new SystemSpike(timestamp, DateTimeOffset.UtcNow, nameof(MoveSystem), SystemPhase.Update, duration, TimeSpan.FromMilliseconds(2), measurement, 1);
    }

    [Test]
    public void MapsTheTraceRelativeToItsWindow()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        Assert.That(dto.Trace.Threads, Is.Not.Empty);
        Assert.That(dto.Trace.Threads.Select(thread => thread.Name), Is.All.Not.Empty);
        Assert.That(dto.Trace.Spans, Is.Not.Empty);
        Assert.That(dto.Trace.Spans.Select(span => span.StartUs), Is.All.GreaterThanOrEqualTo(0));
        Assert.That(dto.Trace.Spans.Select(span => span.StartUs + span.DurationUs), Is.All.LessThanOrEqualTo(dto.Trace.WindowMs * 1000 + 1000));
        Assert.That(dto.Trace.Spans.Any(span => span.Name == "MoveSystem.Update"), Is.True);
    }

    [Test]
    public void MapsTheHistoryAsColumnsOfEqualLength()
    {
        _game.RunFramesAndCapture();
        var state = _game.RunFramesAndCapture();

        var history = StateMapper.Map(state, 1000).History;

        Assert.That(history.Times, Has.Count.GreaterThanOrEqualTo(2));
        foreach (var column in new IReadOnlyCollection<object>[] { history.Entities.Cast<object>().ToArray(), history.AllocatedBytes.Cast<object>().ToArray(), history.SystemMs.Cast<object>().ToArray() })
        {
            Assert.That(column, Has.Count.EqualTo(history.Times.Count));
        }

        Assert.That(history.Systems.Select(series => series.Name), Does.Contain(nameof(MoveSystem)));
        Assert.That(history.Systems.Select(series => series.Values.Count), Is.All.EqualTo(history.Times.Count));
    }

    [Test]
    public void KeepsOnlyTheBusiestSystemsInTheHistory()
    {
        _game.RunFramesAndCapture();
        var state = _game.Session.Latest!;
        var crowded = state with
        {
            History = state.History.Select(sample => sample with
            {
                SystemMeans = Enumerable.Range(0, 30).ToDictionary(index => $"System{index}", index => (double)index)
            }).ToArray()
        };

        var systems = StateMapper.Map(crowded, 1000).History.Systems;

        Assert.That(systems, Has.Count.EqualTo(12));
        Assert.That(systems[0].Name, Is.EqualTo("System29"), "the busiest comes first");
        Assert.That(systems.Select(series => series.Name), Does.Not.Contain("System0"));
    }

    [Test]
    public void KeepsOnlyTheLatestSpans()
    {
        var state = _game.RunFramesAndCapture(20);

        var dto = StateMapper.Map(state, 7);

        Assert.That(state.Trace.Events.Count, Is.GreaterThan(7));
        Assert.That(dto.Trace.Spans, Has.Count.EqualTo(7));
        Assert.That(dto.Trace.Spans.Last().StartUs, Is.EqualTo(dto.Trace.Spans.Max(span => span.StartUs)));
    }

    [Test]
    public void CombinesTheFindingsOfBothAdvisorsWarningsFirst()
    {
        var dto = StateMapper.Map(_game.RunFramesAndCapture(), 1000);

        Assert.That(dto.Findings.Select(finding => finding.Source).Distinct(), Is.SupersetOf(new[] { "world" }));
        Assert.That(dto.Findings.Select(finding => finding.Severity == "warning"), Is.Ordered.Descending);
        Assert.That(dto.Findings.Select(finding => finding.Severity), Is.All.AnyOf("info", "warning"));
    }

    [Test]
    public void ProducesJsonWithoutNonFiniteNumbers()
    {
        var state = _game.RunFramesAndCapture();

        var json = JsonSerializer.Serialize(StateMapper.Map(state, 1000), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        using var document = JsonDocument.Parse(json);
        Assert.That(document.RootElement.GetProperty("world").GetProperty("entities").GetInt32(), Is.EqualTo(301));
        Assert.That(json, Does.Not.Contain("NaN").And.Not.Contain("Infinity"));
    }

    [Test]
    public void MapsAnEmptyTrace()
    {
        var empty = new Monitoring.TraceReport(TraceAnalyzer.Analyze(Array.Empty<TraceEvent>()), Array.Empty<TraceEvent>(), 0, 0);
        var state = _game.RunFramesAndCapture() with { Trace = empty };

        var dto = StateMapper.Map(state, 1000);

        Assert.That(dto.Trace.Spans, Is.Empty);
        Assert.That(dto.Trace.Threads, Is.Empty);
        Assert.That(dto.Trace.Parallelism, Is.Zero);
    }
}
