using System.Diagnostics.Metrics;
using Arch.Extended.Inspector.Analysis;

namespace Arch.Extended.Inspector.Monitoring;

/// <summary>
///     The <see cref="WorldMetrics"/> class
///     publishes the state of a world through <c>System.Diagnostics.Metrics</c>, so it can be collected by OpenTelemetry, Prometheus, dotnet-counters and Grafana.
/// </summary>
/// <remarks>
///     The instruments only read the last <see cref="WorldReport"/> of the <see cref="WorldMonitor"/>.
///     They never touch the world, therefore a collection can happen on any thread at any time.
///     All series carry the <c>arch.world.id</c> tag.
///     How it fits together: the constructor creates the instruments of one <see cref="Meter"/>, in groups: the world as a whole, the findings, the biggest archetypes and the biggest components.
///     Every instrument is a callback that reads the latest <see cref="WorldReport"/> of the monitor when a collector asks, and reports nothing as long as there is none.
/// </remarks>
public sealed class WorldMetrics : IDisposable
{
    /// <summary>
    ///     The name of the <see cref="Meter"/>, to subscribe to it.
    /// </summary>
    public const string MeterName = InspectorMeter.Name;

    private readonly WorldMonitor _monitor;
    private readonly WorldMetricsOptions _options;
    private readonly Meter _meter;
    private readonly KeyValuePair<string, object?> _worldTag;

    /// <summary>
    ///     Creates the instruments.
    /// </summary>
    /// <param name="monitor">The <see cref="WorldMonitor"/> providing the data.</param>
    /// <param name="options">The <see cref="WorldMetricsOptions"/>, or <c>null</c> for the defaults.</param>
    public WorldMetrics(WorldMonitor monitor, WorldMetricsOptions? options = null)
    {
        _monitor = monitor;
        _options = options ?? new WorldMetricsOptions();
        _meter = new Meter(MeterName);
        _worldTag = new KeyValuePair<string, object?>("arch.world.id", monitor.WorldId);

        CreateWorldInstruments();
        CreateFindingInstrument();
        CreateArchetypeInstruments();
        CreateComponentInstruments();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _meter.Dispose();
    }

    /// <summary>
    ///     Creates the instruments of the world as a whole: sizes, memory, fill ratio and structural changes.
    /// </summary>
    private void CreateWorldInstruments()
    {
        ObserveWorld("arch.world.entities", "{entity}", "The amount of entities.", snapshot => snapshot.EntityCount);
        ObserveWorld("arch.world.archetypes", "{archetype}", "The amount of archetypes.", snapshot => snapshot.Archetypes.Count);
        ObserveWorld("arch.world.chunks", "{chunk}", "The amount of allocated chunks.", snapshot => snapshot.ChunkCount);
        ObserveWorld("arch.world.memory.allocated", "By", "The bytes allocated by chunks.", snapshot => snapshot.AllocatedBytes);
        ObserveWorld("arch.world.memory.used", "By", "The bytes occupied by entities.", snapshot => snapshot.UsedBytes);
        ObserveWorld("arch.world.memory.wasted", "By", "The allocated bytes that hold no entity.", snapshot => snapshot.WastedBytes);
        ObserveWorld("arch.world.chunk.fill_ratio", "1", "The share of allocated memory that is used.", snapshot => snapshot.FillRatio);
        ObserveWorld("arch.world.chunk.size", "By", "The chunk size the world was created with.", snapshot => snapshot.BaseChunkSizeBytes);

        ObserveCounter("arch.world.structural_changes", "{change}", "Entities created, destroyed or moved between archetypes.", snapshot => snapshot.StructuralChanges);
        ObserveChurn("arch.world.structural_changes.rate", "{change}/s", "Structural changes per second since the previous refresh.", churn => churn.ChangesPerSecond);
    }

    /// <summary>
    ///     Creates the gauge that counts the advisor findings per severity.
    /// </summary>
    private void CreateFindingInstrument()
    {
        _meter.CreateObservableGauge("arch.advisor.findings", WhenReported<int>(CountFindings), "{finding}", "The amount of advisor findings by severity.");
    }

    /// <summary>
    ///     Counts the findings of every severity, also those without a finding, so that a series drops back to zero instead of vanishing.
    /// </summary>
    private IEnumerable<Measurement<int>> CountFindings(WorldReport report)
    {
        foreach (var severity in (FindingSeverity[])Enum.GetValues(typeof(FindingSeverity)))
        {
            var count = report.Findings.Count(finding => finding.Severity == severity);
            yield return new Measurement<int>(count, _worldTag, new KeyValuePair<string, object?>("severity", severity.ToString().ToLowerInvariant()));
        }
    }

    /// <summary>
    ///     Creates the per archetype instruments, unless <see cref="WorldMetricsOptions.MaxArchetypeSeries"/> switches them off.
    /// </summary>
    private void CreateArchetypeInstruments()
    {
        if (_options.MaxArchetypeSeries <= 0)
        {
            return;
        }

        ObserveArchetypes("arch.archetype.entities", "{entity}", "The amount of entities per archetype.", archetype => archetype.EntityCount);
        ObserveArchetypes("arch.archetype.memory.allocated", "By", "The bytes allocated per archetype.", archetype => archetype.AllocatedBytes);
    }

    /// <summary>
    ///     Creates the per component instruments, unless <see cref="WorldMetricsOptions.MaxComponentSeries"/> switches them off.
    /// </summary>
    private void CreateComponentInstruments()
    {
        if (_options.MaxComponentSeries <= 0)
        {
            return;
        }

        ObserveComponents("arch.component.entities", "{entity}", "The amount of entities per component type.", usage => usage.EntityCount);
        ObserveComponents("arch.component.memory.allocated", "By", "The bytes allocated per component type.", usage => usage.AllocatedBytes);
    }

    /// <summary>
    ///     Adapts a reader of the latest <see cref="WorldReport"/> to the callback of an observable instrument, which reports nothing before the first report exists.
    /// </summary>
    private Func<IEnumerable<Measurement<T>>> WhenReported<T>(Func<WorldReport, IEnumerable<Measurement<T>>> read)
        where T : struct
    {
        return () =>
        {
            var report = _monitor.Latest;
            return report is null ? Array.Empty<Measurement<T>>() : read(report);
        };
    }

    /// <summary>
    ///     Creates a gauge with one value for the world.
    /// </summary>
    private void ObserveWorld<T>(string name, string unit, string description, Func<WorldSnapshot, T> read)
        where T : struct
    {
        _meter.CreateObservableGauge(name, WhenReported(report => new[] { new Measurement<T>(read(report.Snapshot), _worldTag) }), unit, description);
    }

    /// <summary>
    ///     Creates a counter with one value for the world.
    /// </summary>
    private void ObserveCounter(string name, string unit, string description, Func<WorldSnapshot, long> read)
    {
        _meter.CreateObservableCounter(name, WhenReported(report => new[] { new Measurement<long>(read(report.Snapshot), _worldTag) }), unit, description);
    }

    /// <summary>
    ///     Creates a gauge of the <see cref="WorldChurn"/>, which is missing until two snapshots exist.
    /// </summary>
    private void ObserveChurn(string name, string unit, string description, Func<WorldChurn, double> read)
    {
        var measurements = WhenReported(report => report.Churn is { } churn ? new[] { new Measurement<double>(read(churn), _worldTag) } : Array.Empty<Measurement<double>>());
        _meter.CreateObservableGauge(name, measurements, unit, description);
    }

    /// <summary>
    ///     Creates a gauge with one value per archetype for the <see cref="WorldMetricsOptions.MaxArchetypeSeries"/> largest ones,
    ///     which bounds the amount of series a world with thousands of archetypes creates.
    /// </summary>
    private void ObserveArchetypes(string name, string unit, string description, Func<ArchetypeSnapshot, long> read)
    {
        _meter.CreateObservableGauge(
            name,
            WhenReported(report => report.Snapshot.Archetypes
                .OrderByDescending(archetype => archetype.AllocatedBytes)
                .Take(_options.MaxArchetypeSeries)
                .Select(archetype => new Measurement<long>(read(archetype), _worldTag, new KeyValuePair<string, object?>("archetype", archetype.Label)))),
            unit,
            description);
    }

    /// <summary>
    ///     Creates a gauge with one value per component type for the <see cref="WorldMetricsOptions.MaxComponentSeries"/> most used ones,
    ///     which are the first of the snapshot because it orders them by use.
    /// </summary>
    private void ObserveComponents(string name, string unit, string description, Func<ComponentUsage, long> read)
    {
        _meter.CreateObservableGauge(
            name,
            WhenReported(report => report.Snapshot.Components
                .Take(_options.MaxComponentSeries)
                .Select(usage => new Measurement<long>(read(usage), _worldTag, new KeyValuePair<string, object?>("component", usage.Component.Name)))),
            unit,
            description);
    }
}

/// <summary>
///     The <see cref="WorldMetricsOptions"/> class
///     configures which <see cref="WorldMetrics"/> are published.
/// </summary>
public sealed class WorldMetricsOptions
{
    /// <summary>
    ///     How many archetypes are published as their own series, ordered by allocated memory. Zero disables them.
    ///     Every archetype is a label value, so keep this low to protect the metrics backend from high cardinality.
    /// </summary>
    public int MaxArchetypeSeries { get; set; } = 16;

    /// <summary>
    ///     How many component types are published as their own series, ordered by allocated memory. Zero disables them.
    /// </summary>
    public int MaxComponentSeries { get; set; } = 16;
}

/// <summary>
///     The <see cref="InspectorMeter"/> class
///     names the <see cref="Meter"/> all instruments of the inspector belong to.
/// </summary>
public static class InspectorMeter
{
    /// <summary>
    ///     The name to subscribe to, for example in OpenTelemetry <c>AddMeter</c>.
    /// </summary>
    public const string Name = "Arch.Extended.Inspector";
}
