using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Prometheus;
using static Arch.Extended.Inspector.Web.JsonNumbers;

namespace Arch.Extended.Inspector.Web;

/// <summary>
///     The <see cref="MetricsMapper"/> class
///     turns <see cref="MetricFamily"/>s into the JSON contract.
/// </summary>
public static class MetricsMapper
{
    /// <summary>
    ///     Maps metrics.
    /// </summary>
    /// <param name="families">The <see cref="MetricFamily"/>s.</param>
    /// <returns>The <see cref="MetricsDto"/>.</returns>
    public static MetricsDto Map(IEnumerable<MetricFamily> families)
    {
        return new MetricsDto(InspectorMeter.Name, families.Select(Map).ToArray());
    }

    /// <summary>
    ///     Maps one metric. A histogram is reduced to its count and sum per series, the buckets are what <c>/metrics</c> is for.
    /// </summary>
    private static MetricDto Map(MetricFamily family)
    {
        var series = family.Type == MetricType.Histogram
            ? family.Histograms.Select(histogram => new SeriesDto(ToDictionary(histogram.Labels), null, histogram.Count, Finite(histogram.Sum))).ToArray()
            : family.Samples.Select(sample => new SeriesDto(ToDictionary(sample.Labels), Finite(sample.Value), null, null)).ToArray();

        return new MetricDto(family.Name, family.SourceName, family.Type.ToString().ToLowerInvariant(), family.Unit, family.Description, series);
    }

    /// <summary>
    ///     Turns the labels into an object, which is how the dashboard looks them up.
    /// </summary>
    private static Dictionary<string, string> ToDictionary(IReadOnlyList<KeyValuePair<string, string>> labels)
    {
        return labels.ToDictionary(label => label.Key, label => label.Value);
    }
}

/// <summary>
///     The metrics the inspector exports, as the dashboard shows them.
/// </summary>
/// <param name="Meter">The name of the meter, to subscribe to in OpenTelemetry.</param>
/// <param name="Metrics">The exported metrics.</param>
public sealed record MetricsDto(string Meter, IReadOnlyList<MetricDto> Metrics);

/// <summary>
///     One exported metric.
/// </summary>
/// <param name="Name">The Prometheus name.</param>
/// <param name="SourceName">The name of the instrument.</param>
/// <param name="Type"><c>gauge</c>, <c>counter</c> or <c>histogram</c>.</param>
/// <param name="Unit">The unit of the instrument.</param>
/// <param name="Description">What it measures.</param>
/// <param name="Series">The values, one per combination of labels.</param>
public sealed record MetricDto(string Name, string SourceName, string Type, string Unit, string Description, IReadOnlyList<SeriesDto> Series);

/// <summary>
///     The value of a metric for one combination of labels. A histogram has <c>Count</c> and <c>Sum</c> instead of <c>Value</c>.
/// </summary>
public sealed record SeriesDto(IReadOnlyDictionary<string, string> Labels, double? Value, long? Count, double? Sum);
