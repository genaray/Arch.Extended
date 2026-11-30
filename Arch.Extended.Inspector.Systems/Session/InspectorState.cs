using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Cache;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Tracing;

namespace Arch.Extended.Inspector.Systems;

/// <summary>
///     The <see cref="InspectorState"/> record
///     is an immutable picture of everything the inspector knows. It does not reference the world or the systems, so any thread can read it.
/// </summary>
/// <param name="CapturedAt">The moment it was captured.</param>
/// <param name="World">The memory layout of the world and what the advisor found.</param>
/// <param name="Systems">The systems.</param>
/// <param name="Trace">The recent past of the execution trace.</param>
/// <param name="History">How the game changed over the last minutes, the oldest sample first.</param>
/// <param name="Frames">The latest frames.</param>
public sealed record InspectorState(
    DateTimeOffset CapturedAt,
    WorldReport World,
    SystemsReport Systems,
    TraceReport Trace,
    IReadOnlyList<HistorySample> History,
    FrameReport Frames);

/// <summary>
///     The <see cref="SystemsReport"/> record
///     bundles everything known about the systems at one moment.
/// </summary>
/// <param name="Roots">The structure of every root group.</param>
/// <param name="Timings">What was measured of the systems.</param>
/// <param name="Insights">The systems related to the data they work on, the slowest per entity first.</param>
/// <param name="Findings">The <see cref="Finding"/>s of the <see cref="SystemAdvisor"/>.</param>
/// <param name="Spikes">The latest runs that took far longer than usual, the latest first.</param>
public sealed record SystemsReport(
    IReadOnlyList<SystemNode> Roots,
    IReadOnlyList<SystemTiming> Timings,
    IReadOnlyList<SystemInsight> Insights,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<SystemSpike> Spikes);

/// <summary>
///     The <see cref="HistorySample"/> record
///     is how the game looked at one moment, for charts that show how it changed.
/// </summary>
/// <param name="At">When the sample was taken.</param>
/// <param name="Entities">The amount of entities.</param>
/// <param name="AllocatedBytes">The bytes allocated by chunks.</param>
/// <param name="ChangesPerSecond">The structural changes per second since the sample before.</param>
/// <param name="SystemMs">The time the systems directly inside the root groups took per update, added up. Recent, not since the start.</param>
/// <param name="Parallelism">How many threads were busy with traced work on average.</param>
/// <param name="SystemMeans">The recent average update time of every system in milliseconds.</param>
/// <param name="SystemAllocations">The recent average bytes every system allocated per update.</param>
/// <param name="HeapBytes">The bytes the managed heap occupied.</param>
/// <param name="Gc">What the garbage collector did since the sample before.</param>
public sealed record HistorySample(
    DateTimeOffset At,
    int Entities,
    long AllocatedBytes,
    double ChangesPerSecond,
    double SystemMs,
    double Parallelism,
    IReadOnlyDictionary<string, double> SystemMeans,
    IReadOnlyDictionary<string, double> SystemAllocations,
    long HeapBytes,
    GcActivity Gc);

/// <summary>
///     The <see cref="IInspectorStateSource"/> interface
///     is implemented by whatever publishes <see cref="InspectorState"/>s, for example for a dashboard to read.
/// </summary>
public interface IInspectorStateSource
{
    /// <summary>
    ///     The latest state, <c>null</c> until the first one was captured. Can be read from any thread.
    /// </summary>
    InspectorState? Latest { get; }
}
