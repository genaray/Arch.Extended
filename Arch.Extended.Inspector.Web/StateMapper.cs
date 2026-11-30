using System.Diagnostics;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Layout;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Systems;
using static Arch.Extended.Inspector.Web.JsonNumbers;

namespace Arch.Extended.Inspector.Web;

/// <summary>
///     The <see cref="StateMapper"/> class
///     turns an <see cref="InspectorState"/> into the JSON contract. Types are written as names, and numbers are made safe for JSON.
/// </summary>
/// <remarks>
///     <see cref="Map"/> fills the <see cref="StateDto"/> part by part, in the order of its properties: world, systems, trace, findings, history, frames. The methods below follow that order,
///     each part followed by the helpers that only it uses. The helpers shared by all parts, which convert units and cut digits, are at the end.
///     The DTOs are in <c>StateDto.cs</c>. Their property names are what the JavaScript of the dashboard reads, so renaming one breaks the dashboard.
/// </remarks>
public static class StateMapper
{
    private const int MaxHistorySystems = 12;
    private const int MaxFrameSystems = 8;
    private const int FrameDigits = 3;
    private const double MicrosecondsPerSecond = 1_000_000d;
    private const string OtherSystems = "Other systems";

    /// <summary>
    ///     How many chunks of one archetype are described, so that a world with a million entities does not make the state huge.
    /// </summary>
    public const int MaxChunksPerArchetype = 4096;

    /// <summary>
    ///     Maps a state.
    /// </summary>
    /// <param name="state">The <see cref="InspectorState"/>.</param>
    /// <param name="maxSpans">How many of the latest spans of the trace are included.</param>
    /// <returns>The <see cref="StateDto"/>.</returns>
    public static StateDto Map(InspectorState state, int maxSpans)
    {
        return new StateDto(
            true,
            state.CapturedAt,
            MapWorld(state.World.Snapshot, state.World.Churn),
            MapSystems(state.Systems, state.Trace),
            MapTrace(state.Trace, maxSpans),
            MapFindings(state),
            MapHistory(state.History),
            MapFrames(state.Frames, state.Trace));
    }

    /// <summary>
    ///     Maps the world, with the churn if there is a previous snapshot to compare with.
    /// </summary>
    private static WorldDto MapWorld(WorldSnapshot snapshot, WorldChurn? churn)
    {
        return new WorldDto(
            snapshot.WorldId,
            snapshot.EntityCount,
            snapshot.Archetypes.Count,
            snapshot.ChunkCount,
            snapshot.AllocatedBytes,
            snapshot.UsedBytes,
            snapshot.WastedBytes,
            Finite(snapshot.FillRatio),
            snapshot.BaseChunkSizeBytes,
            snapshot.StructuralChanges,
            Finite(churn?.ChangesPerSecond ?? 0),
            snapshot.Archetypes.Select(MapArchetype).ToArray(),
            snapshot.Components.Select(MapComponent).ToArray(),
            (churn?.Archetypes ?? Array.Empty<ArchetypeChurn>()).Select(item => new ChurnDto(item.Label, item.Changes, Finite(item.ChangesPerSecond))).ToArray());
    }

    /// <summary>
    ///     Maps an archetype. The chunk fill is cut at <see cref="MaxChunksPerArchetype"/>.
    /// </summary>
    private static ArchetypeDto MapArchetype(ArchetypeSnapshot archetype)
    {
        return new ArchetypeDto(
            archetype.Label,
            archetype.Components.Select(component => component.Name).ToArray(),
            archetype.Components.Select(component => component.Type.FullName ?? component.Name).ToArray(),
            archetype.EntityCount,
            archetype.EntityCapacity,
            archetype.ChunkCount,
            archetype.BytesPerEntity,
            archetype.AllocatedBytes,
            archetype.UsedBytes,
            Finite(archetype.FillRatio),
            archetype.ChunkSizeBytes,
            archetype.EntitiesPerChunk,
            archetype.Version,
            archetype.ChunkEntityCounts.Take(MaxChunksPerArchetype).ToArray());
    }

    /// <summary>
    ///     Maps a component usage including its memory layout.
    /// </summary>
    private static ComponentDto MapComponent(ComponentUsage usage)
    {
        var component = usage.Component;
        return new ComponentDto(
            component.Name,
            component.Type.FullName ?? component.Name,
            component.ByteSize,
            usage.EntityCount,
            usage.ArchetypeCount,
            usage.AllocatedBytes,
            usage.UsedBytes,
            component.ContainsReferences,
            component.ReorderSavings,
            component.Layout is null ? null : MapLayout(component.Layout));
    }

    /// <summary>
    ///     Maps a struct layout and, recursively, the layouts of its struct fields.
    /// </summary>
    private static LayoutDto MapLayout(StructLayout layout)
    {
        return new LayoutDto(
            layout.Size,
            layout.PaddingBytes,
            layout.FitsCacheLines,
            layout.ElementsPerCacheLine,
            layout.Fields.Select(field => new LayoutFieldDto(field.Name, field.Type, field.Offset, field.Size, field.IsReference, field.Inner is null ? null : MapLayout(field.Inner))).ToArray(),
            layout.Gaps.Select(gap => new LayoutGapDto(gap.Offset, gap.Size)).ToArray());
    }

    /// <summary>
    ///     Maps the systems, their timings, insights and spikes. Findings travel in the top level list instead.
    /// </summary>
    private static SystemsDto MapSystems(SystemsReport systems, TraceReport trace)
    {
        return new SystemsDto(
            systems.Roots.Select(MapNode).ToArray(),
            systems.Timings.Select(MapTiming).ToArray(),
            systems.Insights.Select(MapInsight).ToArray(),
            systems.Spikes.Select(spike => MapSpike(spike, trace)).ToArray());
    }

    /// <summary>
    ///     Maps a system or group and everything inside of it.
    /// </summary>
    private static SystemNodeDto MapNode(SystemNode node)
    {
        return new SystemNodeDto(
            node.Name,
            node.SystemType.Name,
            node.Kind.ToString(),
            node.Enabled,
            node.Access?.Reads.Select(type => type.Name).ToArray() ?? Array.Empty<string>(),
            node.Access?.Writes.Select(type => type.Name).ToArray() ?? Array.Empty<string>(),
            node.Access is { IsExclusive: false },
            node.RunsAlone,
            node.WaitsFor.Select(wait => new SystemWaitDto(wait.Sibling, wait.Reason.ToString())).ToArray(),
            node.Children.Select(MapNode).ToArray());
    }

    /// <summary>
    ///     Maps the timing of a phase of a system.
    /// </summary>
    private static TimingDto MapTiming(SystemTiming timing)
    {
        return new TimingDto(
            timing.Name,
            timing.Phase.ToString(),
            timing.Count,
            Ms(timing.Total),
            Ms(timing.Mean),
            Ms(timing.Min),
            Ms(timing.Max),
            Ms(timing.Last),
            Ms(timing.P50),
            Ms(timing.P95),
            Ms(timing.P99),
            MapAllocation(timing),
            MapChanges(timing));
    }

    /// <summary>
    ///     Maps what the runs allocated, <c>null</c> if no run was measured.
    /// </summary>
    private static AllocationDto? MapAllocation(SystemTiming timing)
    {
        var runs = timing.Runs;
        return runs.Measured == 0
            ? null
            : new AllocationDto(runs.Measured, Finite(runs.AllocatedMean), runs.AllocatedLast, runs.AllocatedMax, runs.RunsWithCollection);
    }

    /// <summary>
    ///     Maps the structural changes the runs made, <c>null</c> if no run was measured.
    /// </summary>
    private static ChangesDto? MapChanges(SystemTiming timing)
    {
        return timing.Runs.Measured == 0 ? null : new ChangesDto(Finite(timing.Runs.ChangesMean), timing.Runs.ChangesTotal);
    }

    /// <summary>
    ///     Maps the relation of a system to its data.
    /// </summary>
    private static InsightDto MapInsight(SystemInsight insight)
    {
        return new InsightDto(
            insight.Name,
            insight.Entities,
            insight.BytesTouched,
            insight.WorkingSet.ToString(),
            Ms(insight.Mean),
            Finite(insight.NanosecondsPerEntity),
            Finite(insight.GigabytesPerSecond));
    }

    /// <summary>
    ///     Maps a spike. The position in the trace lets the dashboard jump to it on the timeline.
    /// </summary>
    private static SpikeDto MapSpike(SystemSpike spike, TraceReport trace)
    {
        var run = spike.Measurement;
        return new SpikeDto(
            spike.Name,
            spike.Phase.ToString(),
            Ms(spike.Duration),
            Ms(spike.Typical),
            Finite(spike.Factor),
            spike.At.ToUnixTimeMilliseconds(),
            StartInTrace(spike.Timestamp, spike.Duration, trace),
            run?.AllocatedBytes,
            run is null ? -1 : OldestCollection(run.Value),
            spike.ThreadId);
    }

    /// <summary>
    ///     The oldest generation the garbage collector cleaned during a run, <c>-1</c> if it did not run.
    /// </summary>
    private static int OldestCollection(RunMeasurement run)
    {
        return run.Gen2 > 0 ? 2 : run.Gen1 > 0 ? 1 : run.Gen0 > 0 ? 0 : -1;
    }

    /// <summary>
    ///     Maps the analysis of the trace and its latest spans.
    /// </summary>
    private static TraceDto MapTrace(TraceReport trace, int maxSpans)
    {
        var analysis = trace.Analysis;
        return new TraceDto(
            Ms(analysis.Window),
            Ms(analysis.TotalWork),
            Finite(analysis.Parallelism),
            Finite(analysis.LoadImbalance),
            analysis.Threads.Select(thread => new ThreadDto(
                thread.ThreadId,
                ThreadName(thread.ThreadName, thread.ThreadId),
                Ms(thread.Busy),
                Finite(thread.Utilization),
                thread.EventCount,
                thread.DistinctCores,
                thread.CoreMigrations)).ToArray(),
            analysis.Cores.Select(core => new CoreDto(core.Core, Ms(core.Busy), Finite(core.Utilization), core.EventCount)).ToArray(),
            MapSpans(trace, maxSpans));
    }

    /// <summary>
    ///     Maps the latest <paramref name="maxSpans"/> spans, with times relative to the start of the window and spans that began before it cut at its start.
    /// </summary>
    private static SpanDto[] MapSpans(TraceReport trace, int maxSpans)
    {
        var events = trace.Events;
        var skip = Math.Max(0, events.Count - maxSpans);

        return events
            .Skip(skip)
            .Select(span =>
            {
                var start = Math.Max(span.StartTimestamp, trace.WindowStart);
                return new SpanDto(
                    span.Name,
                    span.ThreadId,
                    span.Core,
                    Microseconds(start - trace.WindowStart),
                    Microseconds(Math.Max(0, span.EndTimestamp - start)));
            })
            .ToArray();
    }

    /// <summary>
    ///     Merges the findings of the world and of the systems, the warnings first.
    /// </summary>
    private static IReadOnlyList<FindingDto> MapFindings(InspectorState state)
    {
        return state.World.Findings.Select(finding => MapFinding(finding, "world"))
            .Concat(state.Systems.Findings.Select(finding => MapFinding(finding, "systems")))
            .OrderByDescending(finding => finding.Severity == "warning")
            .ToArray();
    }

    /// <summary>
    ///     Maps one finding. <paramref name="source"/> tells the dashboard which advisor raised it.
    /// </summary>
    private static FindingDto MapFinding(Finding finding, string source)
    {
        return new FindingDto(finding.RuleId, finding.Severity.ToString().ToLowerInvariant(), finding.Subject, finding.Message, finding.Suggestion, source);
    }

    /// <summary>
    ///     Maps the history as parallel columns, one list per value, which charts can use as they are.
    /// </summary>
    private static HistoryDto MapHistory(IReadOnlyList<HistorySample> history)
    {
        return new HistoryDto(
            history.Select(sample => sample.At.ToUnixTimeMilliseconds()).ToArray(),
            history.Select(sample => sample.Entities).ToArray(),
            history.Select(sample => sample.AllocatedBytes).ToArray(),
            history.Select(sample => Finite(sample.ChangesPerSecond)).ToArray(),
            history.Select(sample => Finite(sample.SystemMs)).ToArray(),
            history.Select(sample => Finite(sample.Parallelism)).ToArray(),
            Series(history, sample => sample.SystemMeans),
            Series(history, sample => sample.SystemAllocations),
            history.Select(sample => sample.HeapBytes).ToArray(),
            history.Select(sample => new GcCollectionsDto(sample.Gc.Gen0, sample.Gc.Gen1, sample.Gc.Gen2)).ToArray(),
            history.Select(sample => Ms(sample.Gc.Pause)).ToArray());
    }

    /// <summary>
    ///     One series for each of the systems with the largest values over the whole history.
    /// </summary>
    private static HistorySeriesDto[] Series(IReadOnlyList<HistorySample> history, Func<HistorySample, IReadOnlyDictionary<string, double>> valuesOf)
    {
        var largest = history
            .SelectMany(sample => valuesOf(sample))
            .GroupBy(pair => pair.Key)
            .OrderByDescending(group => group.Sum(pair => pair.Value))
            .Take(MaxHistorySystems)
            .Select(group => group.Key);

        return largest
            .Select(name => new HistorySeriesDto(name, history.Select(sample => valuesOf(sample).TryGetValue(name, out var value) ? Finite(value) : 0).ToArray()))
            .ToArray();
    }

    /// <summary>
    ///     The frames as columns: the systems that took most get a series each, all the others are added up as one, so the picture stays readable and the state small.
    /// </summary>
    private static FramesDto MapFrames(FrameReport report, TraceReport trace)
    {
        var frames = report.Frames;
        if (frames.Count == 0)
        {
            return new FramesDto(Array.Empty<long>(), Array.Empty<double>(), Array.Empty<double?>(), Array.Empty<HistorySeriesDto>());
        }

        return new FramesDto(
            frames.Select(frame => frame.At.ToUnixTimeMilliseconds()).ToArray(),
            frames.Select(frame => Rounded(Ms(frame.Interval))).ToArray(),
            frames.Select(frame => StartInTrace(frame.EndTimestamp, frame.Interval, trace)).ToArray(),
            MapFrameSeries(report));
    }

    /// <summary>
    ///     One series for each of the systems that took most over all frames, and one for all the others together if there are any.
    /// </summary>
    private static List<HistorySeriesDto> MapFrameSeries(FrameReport report)
    {
        var frames = report.Frames;
        var largest = Enumerable.Range(0, report.Systems.Count)
            .OrderByDescending(slot => frames.Sum(frame => TimeOf(frame, slot).Ticks))
            .Take(MaxFrameSystems)
            .ToArray();
        var others = Enumerable.Range(0, report.Systems.Count).Except(largest).ToArray();

        var series = largest
            .Select(slot => new HistorySeriesDto(report.Systems[slot], frames.Select(frame => Rounded(Ms(TimeOf(frame, slot)))).ToArray()))
            .ToList();
        if (others.Length > 0)
        {
            series.Add(new HistorySeriesDto(OtherSystems, frames.Select(frame => Rounded(Ms(TimeSpan.FromTicks(others.Sum(slot => TimeOf(frame, slot).Ticks))))).ToArray()));
        }

        return series;
    }

    /// <summary>
    ///     What a system did in a frame. A system that was added after the frame has no value in it.
    /// </summary>
    private static TimeSpan TimeOf(FrameSample frame, int slot)
    {
        return slot < frame.SystemTimes.Length ? frame.SystemTimes[slot] : TimeSpan.Zero;
    }

    /// <summary>
    ///     Where something that ended at a timestamp and took a duration starts in the window of the trace, <c>null</c> if the window starts after it did.
    /// </summary>
    private static double? StartInTrace(long endTimestamp, TimeSpan duration, TraceReport trace)
    {
        var start = endTimestamp - (long)(duration.TotalSeconds * Stopwatch.Frequency);
        return start >= trace.WindowStart ? Microseconds(start - trace.WindowStart) : null;
    }

    /// <summary>
    ///     Rounds a time so that the JSON of 300 frames does not carry digits nobody can see.
    /// </summary>
    private static double Rounded(double value)
    {
        return Math.Round(value, FrameDigits);
    }

    /// <summary>
    ///     Names a thread, falling back to its id if it has no name.
    /// </summary>
    private static string ThreadName(string? name, int id)
    {
        return string.IsNullOrEmpty(name) ? $"Thread {id}" : name;
    }

    /// <summary>
    ///     Converts a difference of timestamps into microseconds, the unit of the trace.
    /// </summary>
    private static double Microseconds(long stopwatchTicks)
    {
        return Finite(stopwatchTicks * MicrosecondsPerSecond / Stopwatch.Frequency);
    }

    /// <summary>
    ///     Converts a duration into milliseconds, the unit of the contract.
    /// </summary>
    private static double Ms(TimeSpan time)
    {
        return Finite(time.TotalMilliseconds);
    }
}

/// <summary>
///     Makes numbers safe for the JSON contract.
/// </summary>
internal static class JsonNumbers
{
    /// <summary>
    ///     Replaces <c>NaN</c> and infinity with zero, because JSON has no way to write them and the serializer would throw.
    /// </summary>
    /// <param name="value">The number.</param>
    /// <returns>The number, or zero if it is not finite.</returns>
    public static double Finite(double value)
    {
        return double.IsFinite(value) ? value : 0;
    }
}
