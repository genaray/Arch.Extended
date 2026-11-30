namespace Arch.Extended.Inspector.Web;

/// <summary>
///     The JSON contract between the server and the dashboard. Times are in milliseconds unless the name says otherwise, sizes are in bytes.
/// </summary>
/// <param name="Ready">Always <c>true</c>, a server without a state yet answers <c>{"ready":false}</c>.</param>
/// <param name="CapturedAt">When the state was captured.</param>
/// <param name="World">The world.</param>
/// <param name="Systems">The systems.</param>
/// <param name="Trace">The recent execution trace.</param>
/// <param name="Findings">What the advisors found, warnings first.</param>
/// <param name="History">How the game changed over the last minutes.</param>
/// <param name="Frames">The latest frames, one by one.</param>
public sealed record StateDto(
    bool Ready,
    DateTimeOffset CapturedAt,
    WorldDto World,
    SystemsDto Systems,
    TraceDto Trace,
    IReadOnlyList<FindingDto> Findings,
    HistoryDto History,
    FramesDto Frames);

/// <summary>
///     The memory layout of the world.
/// </summary>
public sealed record WorldDto(
    int Id,
    int Entities,
    int Archetypes,
    int Chunks,
    long AllocatedBytes,
    long UsedBytes,
    long WastedBytes,
    double FillRatio,
    int ChunkSizeBytes,
    long StructuralChanges,
    double ChangesPerSecond,
    IReadOnlyList<ArchetypeDto> ArchetypeList,
    IReadOnlyList<ComponentDto> ComponentList,
    IReadOnlyList<ChurnDto> Churn);

/// <summary>
///     One archetype. <c>ChunkEntities</c> tells how many entities each chunk holds, in the order of the chunks, only of the first
///     <see cref="StateMapper.MaxChunksPerArchetype"/> if there are more, <c>Chunks</c> tells how many there are.
/// </summary>
public sealed record ArchetypeDto(
    string Label,
    IReadOnlyList<string> Components,
    IReadOnlyList<string> ComponentTypes,
    int Entities,
    int Capacity,
    int Chunks,
    int BytesPerEntity,
    long AllocatedBytes,
    long UsedBytes,
    double FillRatio,
    int ChunkSizeBytes,
    int EntitiesPerChunk,
    long Version,
    IReadOnlyList<int> ChunkEntities);

/// <summary>
///     One component type.
/// </summary>
public sealed record ComponentDto(
    string Name,
    string FullName,
    int ByteSize,
    long Entities,
    int Archetypes,
    long AllocatedBytes,
    long UsedBytes,
    bool ContainsReferences,
    int ReorderSavings,
    LayoutDto? Layout);

/// <summary>
///     How the runtime lays a struct out in memory.
/// </summary>
/// <param name="Size">The size in bytes.</param>
/// <param name="PaddingBytes">How many bytes no field uses.</param>
/// <param name="FitsCacheLines"><c>true</c> if the elements of an array of it never straddle two cache lines.</param>
/// <param name="ElementsPerCacheLine">How many elements fit into one cache line, zero if one is larger than a line.</param>
/// <param name="Fields">The fields in the order they lie in memory.</param>
/// <param name="Gaps">The bytes between and after the fields that none of them uses.</param>
public sealed record LayoutDto(
    int Size,
    int PaddingBytes,
    bool FitsCacheLines,
    int ElementsPerCacheLine,
    IReadOnlyList<LayoutFieldDto> Fields,
    IReadOnlyList<LayoutGapDto> Gaps);

/// <summary>
///     One field of a struct. The offset is from the start of the struct the field belongs to.
/// </summary>
public sealed record LayoutFieldDto(string Name, string Type, int Offset, int Size, bool IsReference, LayoutDto? Inner);

/// <summary>
///     A stretch of bytes of a struct that no field uses.
/// </summary>
public sealed record LayoutGapDto(int Offset, int Size);

/// <summary>
///     The structural changes of one archetype since the previous state.
/// </summary>
public sealed record ChurnDto(string Label, long Changes, double PerSecond);

/// <summary>
///     The systems.
/// </summary>
public sealed record SystemsDto(
    IReadOnlyList<SystemNodeDto> Roots,
    IReadOnlyList<TimingDto> Timings,
    IReadOnlyList<InsightDto> Insights,
    IReadOnlyList<SpikeDto> Spikes);

/// <summary>
///     A system or a group.
/// </summary>
/// <param name="Name">The name that timings refer to.</param>
/// <param name="Type">The type name.</param>
/// <param name="Kind">One of <c>System</c>, <c>Group</c>, <c>ParallelGroup</c>, <c>FixedStepGroup</c>.</param>
/// <param name="Enabled">If it takes part in the update.</param>
/// <param name="Reads">The components it declared to read.</param>
/// <param name="Writes">The components it declared to write.</param>
/// <param name="Declared">If it declared what it touches at all.</param>
/// <param name="BlocksParallelism">If it sits in a parallel group and runs alone, which is <c>RunsAlone</c> of the node.</param>
/// <param name="WaitsFor">The earlier systems of the same parallel group it waits for, empty in any other group.</param>
/// <param name="Children">The systems of a group in the order they run.</param>
public sealed record SystemNodeDto(
    string Name,
    string Type,
    string Kind,
    bool Enabled,
    IReadOnlyList<string> Reads,
    IReadOnlyList<string> Writes,
    bool Declared,
    bool BlocksParallelism,
    IReadOnlyList<SystemWaitDto> WaitsFor,
    IReadOnlyList<SystemNodeDto> Children);

/// <summary>
///     A system that another system of its parallel group waits for.
/// </summary>
/// <param name="System">The index of that system among the children of the group.</param>
/// <param name="Reason">One of <c>Conflict</c>, <c>Order</c>, <c>Barrier</c>.</param>
public sealed record SystemWaitDto(int System, string Reason);

/// <summary>
///     How long one phase of one system took.
/// </summary>
public sealed record TimingDto(
    string Name,
    string Phase,
    long Count,
    double TotalMs,
    double MeanMs,
    double MinMs,
    double MaxMs,
    double LastMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    AllocationDto? Allocation,
    ChangesDto? Changes);

/// <summary>
///     What the runs of a system allocated, on the thread that ran it.
/// </summary>
/// <param name="Runs">How many runs were measured.</param>
/// <param name="MeanBytes">The bytes a run allocated on average.</param>
/// <param name="LastBytes">The bytes the latest run allocated.</param>
/// <param name="MaxBytes">The most bytes a single run allocated.</param>
/// <param name="RunsWithCollection">In how many runs the garbage collector ran meanwhile.</param>
public sealed record AllocationDto(long Runs, double MeanBytes, long LastBytes, long MaxBytes, long RunsWithCollection);

/// <summary>
///     How many entities a system created, destroyed or moved to another archetype.
/// </summary>
/// <param name="MeanPerRun">How many entities a run changed on average.</param>
/// <param name="Total">How many entities it changed since it was first measured.</param>
public sealed record ChangesDto(double MeanPerRun, long Total);

/// <summary>
///     A system related to the data it works on.
/// </summary>
public sealed record InsightDto(
    string Name,
    long Entities,
    long BytesTouched,
    string WorkingSet,
    double MeanMs,
    double NsPerEntity,
    double GbPerSecond);

/// <summary>
///     One run of a system that took far longer than usual.
/// </summary>
/// <param name="Name">The name of the system.</param>
/// <param name="Phase">The phase that ran.</param>
/// <param name="DurationMs">How long the run took.</param>
/// <param name="TypicalMs">How long runs take usually.</param>
/// <param name="Factor">How many times longer than usual the run took.</param>
/// <param name="At">When the run ended, in milliseconds since 1970 (UTC).</param>
/// <param name="StartUs">Where the run starts in the trace in microseconds from its start, <c>null</c> if the trace does not reach back that far anymore.</param>
/// <param name="AllocatedBytes">The bytes the run allocated, <c>null</c> if that was not measured.</param>
/// <param name="CollectionGeneration">The oldest generation the garbage collector cleaned during the run: 0, 1 or 2. <c>-1</c> if it did not run, or if that was not measured.</param>
/// <param name="Thread">The id of the thread that ran the system.</param>
public sealed record SpikeDto(
    string Name,
    string Phase,
    double DurationMs,
    double TypicalMs,
    double Factor,
    long At,
    double? StartUs,
    long? AllocatedBytes,
    int CollectionGeneration,
    int Thread);

/// <summary>
///     The recent execution trace.
/// </summary>
public sealed record TraceDto(
    double WindowMs,
    double TotalWorkMs,
    double Parallelism,
    double LoadImbalance,
    IReadOnlyList<ThreadDto> Threads,
    IReadOnlyList<CoreDto> Cores,
    IReadOnlyList<SpanDto> Spans);

/// <summary>
///     How busy a thread was.
/// </summary>
public sealed record ThreadDto(int Id, string Name, double BusyMs, double Utilization, int Events, int Cores, int Migrations);

/// <summary>
///     How busy a logical processor was.
/// </summary>
public sealed record CoreDto(int Core, double BusyMs, double Utilization, int Events);

/// <summary>
///     One span of work. <c>StartUs</c> is relative to the start of the window.
/// </summary>
public sealed record SpanDto(string Name, int Thread, int Core, double StartUs, double DurationUs);

/// <summary>
///     One observation of an advisor.
/// </summary>
/// <param name="RuleId">The id of the rule.</param>
/// <param name="Severity"><c>info</c> or <c>warning</c>.</param>
/// <param name="Subject">What it is about.</param>
/// <param name="Message">What was observed.</param>
/// <param name="Suggestion">What to do about it.</param>
/// <param name="Source"><c>world</c> or <c>systems</c>.</param>
public sealed record FindingDto(string RuleId, string Severity, string Subject, string Message, string Suggestion, string Source);

/// <summary>
///     How the game changed over the last minutes. Every list has one value per sample, the oldest first, so charts can use them as they are.
/// </summary>
/// <param name="Times">When each sample was taken, in milliseconds since 1970 (UTC).</param>
/// <param name="Entities">The amount of entities.</param>
/// <param name="AllocatedBytes">The bytes allocated by chunks.</param>
/// <param name="ChangesPerSecond">The structural changes per second.</param>
/// <param name="SystemMs">The time all systems took per update, recently.</param>
/// <param name="Parallelism">How many threads were busy on average.</param>
/// <param name="Systems">The recent update time of the systems that took the longest.</param>
/// <param name="SystemAllocations">The recent bytes per update of the systems that allocated the most.</param>
/// <param name="HeapBytes">The bytes the managed heap occupied.</param>
/// <param name="GcCollections">How many collections of the garbage collector happened since the sample before, by the oldest generation they cleaned.</param>
/// <param name="GcPauseMs">How long the game was stopped by the garbage collector since the sample before.</param>
public sealed record HistoryDto(
    IReadOnlyList<long> Times,
    IReadOnlyList<int> Entities,
    IReadOnlyList<long> AllocatedBytes,
    IReadOnlyList<double> ChangesPerSecond,
    IReadOnlyList<double> SystemMs,
    IReadOnlyList<double> Parallelism,
    IReadOnlyList<HistorySeriesDto> Systems,
    IReadOnlyList<HistorySeriesDto> SystemAllocations,
    IReadOnlyList<long> HeapBytes,
    IReadOnlyList<GcCollectionsDto> GcCollections,
    IReadOnlyList<double> GcPauseMs);

/// <summary>
///     How many collections of each generation happened during a period.
/// </summary>
public sealed record GcCollectionsDto(int Gen0, int Gen1, int Gen2);

/// <summary>
///     The recent update time of one system over time, in milliseconds.
/// </summary>
public sealed record HistorySeriesDto(string Name, IReadOnlyList<double> Values);

/// <summary>
///     The latest frames as columns, the oldest first, to draw one bar for every frame.
/// </summary>
/// <param name="Times">When each frame ended, in milliseconds since 1970 (UTC).</param>
/// <param name="IntervalMs">How long each frame took, everything the game does included.</param>
/// <param name="StartUs">Where each frame starts in the trace in microseconds from its start, <c>null</c> if the trace does not reach back that far anymore.</param>
/// <param name="Systems">What the systems that took most contributed to each frame in milliseconds, and the others together as one series.</param>
public sealed record FramesDto(
    IReadOnlyList<long> Times,
    IReadOnlyList<double> IntervalMs,
    IReadOnlyList<double?> StartUs,
    IReadOnlyList<HistorySeriesDto> Systems);
