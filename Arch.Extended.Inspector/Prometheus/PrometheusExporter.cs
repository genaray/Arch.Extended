using System.Diagnostics.Metrics;
using System.Globalization;
using Arch.Extended.Inspector.Monitoring;

namespace Arch.Extended.Inspector.Prometheus;

/// <summary>
///     The <see cref="PrometheusExporter"/> class
///     listens to the instruments of a <see cref="Meter"/> and turns what they measure into <see cref="MetricFamily"/>s, ready to be scraped by Prometheus or Grafana Alloy.
/// </summary>
/// <remarks>
///     <para>
///         Observable gauges and counters are read when <see cref="Collect"/> is called, histograms collect every value they receive from then on.
///         Other kinds of instruments are ignored. Instruments that appear after the exporter was created are picked up, instruments whose meter is disposed vanish.
///     </para>
///     <para>
///         Histograms use the same bucket bounds for all instruments, the default ones suit durations in seconds.
///         The class is thread-safe, a value can be recorded while a scrape runs.
///     </para>
///     <para>
///         How it fits together: the constructor starts a <see cref="MeterListener"/>. For every instrument of the meter that can be exported it creates an <c>InstrumentState</c>,
///         which keeps one <c>Series</c> (a value, or the buckets of a histogram) per combination of labels, and hands every measurement to it.
///         <see cref="Collect"/> clears the series of gauges and counters, asks the observable instruments to report again, and turns the states into <see cref="MetricFamily"/>s.
///         <see cref="PrometheusTextFormat"/> writes those as text, <see cref="PrometheusNames"/> translates the names.
///     </para>
/// </remarks>
public sealed class PrometheusExporter : IDisposable
{
    /// <summary>
    ///     The default bucket bounds in seconds, from a tenth of a millisecond to a second.
    /// </summary>
    public static readonly IReadOnlyList<double> DefaultDurationBounds = new[]
    {
        0.0001, 0.00025, 0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1
    };

    private const string LabelSeparator = "\u001f";
    private const string LabelPairSeparator = "\u001e";

    private readonly string _meterName;
    private readonly IReadOnlyList<double> _bounds;
    private readonly MeterListener _listener = new();
    private readonly object _instrumentsGate = new();
    private readonly object _collectGate = new();
    private readonly List<InstrumentState> _instruments = new();

    /// <summary>
    ///     Creates a new <see cref="PrometheusExporter"/> and starts listening.
    /// </summary>
    /// <param name="meterName">The name of the <see cref="Meter"/> to export, <c>null</c> for <see cref="InspectorMeter.Name"/>.</param>
    /// <param name="histogramBounds">The upper bounds of the histogram buckets in ascending order, <c>null</c> for <see cref="DefaultDurationBounds"/>.</param>
    public PrometheusExporter(string? meterName = null, IReadOnlyList<double>? histogramBounds = null)
    {
        _meterName = meterName ?? InspectorMeter.Name;
        _bounds = histogramBounds ?? DefaultDurationBounds;

        _listener.InstrumentPublished = OnInstrumentPublished;
        _listener.MeasurementsCompleted = OnMeasurementsCompleted;
        _listener.SetMeasurementEventCallback<int>((_, value, tags, state) => ((InstrumentState)state!).Record(value, tags));
        _listener.SetMeasurementEventCallback<long>((_, value, tags, state) => ((InstrumentState)state!).Record(value, tags));
        _listener.SetMeasurementEventCallback<double>((_, value, tags, state) => ((InstrumentState)state!).Record(value, tags));
        _listener.Start();
    }

    /// <summary>
    ///     Reads all observable instruments and returns everything measured.
    /// </summary>
    /// <returns>The <see cref="MetricFamily"/>s ordered by name. Metrics that have no value yet are left out.</returns>
    public IReadOnlyList<MetricFamily> Collect()
    {
        lock (_collectGate)
        {
            // Copied so that the observable callbacks below run without holding the lock of the list.
            InstrumentState[] states;
            lock (_instrumentsGate)
            {
                states = _instruments.ToArray();
            }

            // A series that is not reported anymore, for example an archetype that dropped out of the top list, must disappear.
            foreach (var state in states.Where(state => state.Type != MetricType.Histogram))
            {
                state.Clear();
            }

            _listener.RecordObservableInstruments();

            return states
                .Select(state => state.ToFamily())
                .GroupBy(family => family.Name, StringComparer.Ordinal)
                .Select(Merge)
                .OrderBy(family => family.Name, StringComparer.Ordinal)
                .ToArray();
        }
    }

    /// <summary>
    ///     Collects and writes the text exposition format.
    /// </summary>
    /// <returns>The text to serve to Prometheus.</returns>
    public string CollectText()
    {
        return PrometheusTextFormat.ToText(Collect());
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _listener.Dispose();
    }

    /// <summary>
    ///     Subscribes to an instrument of the exported meter, using its <see cref="InstrumentState"/> as listener state so that measurements find their way back.
    /// </summary>
    private void OnInstrumentPublished(Instrument instrument, MeterListener listener)
    {
        if (instrument.Meter.Name != _meterName || TypeOf(instrument) is not { } type)
        {
            return;
        }

        var state = new InstrumentState(instrument, type, _bounds);
        lock (_instrumentsGate)
        {
            _instruments.Add(state);
        }

        listener.EnableMeasurementEvents(instrument, state);
    }

    /// <summary>
    ///     Maps an instrument to the <see cref="MetricType"/> it is exported as.
    /// </summary>
    /// <returns>The type, <c>null</c> for instruments that are not exported (plain counters, up-down counters).</returns>
    private static MetricType? TypeOf(Instrument instrument)
    {
        var type = instrument.GetType();
        if (!type.IsGenericType)
        {
            return null;
        }

        var definition = type.GetGenericTypeDefinition();
        if (definition == typeof(Histogram<>))
        {
            return MetricType.Histogram;
        }

        if (definition == typeof(ObservableGauge<>))
        {
            return MetricType.Gauge;
        }

        return definition == typeof(ObservableCounter<>) ? MetricType.Counter : null;
    }

    /// <summary>
    ///     Forgets an instrument whose meter was disposed.
    /// </summary>
    private void OnMeasurementsCompleted(Instrument instrument, object? state)
    {
        lock (_instrumentsGate)
        {
            _instruments.RemoveAll(candidate => ReferenceEquals(candidate, state));
        }
    }

    /// <summary>
    ///     Combines families of the same Prometheus name, which happens if several meters share the exported name.
    /// </summary>
    private static MetricFamily Merge(IGrouping<string, MetricFamily> group)
    {
        var first = group.First();
        if (group.Count() == 1)
        {
            return first;
        }

        // Two meters of the same name can report the same instrument, the latest value of a series wins.
        var samples = group.SelectMany(family => family.Samples).GroupBy(sample => LabelKey(sample.Labels)).Select(sameLabels => sameLabels.Last()).ToArray();
        var histograms = group.SelectMany(family => family.Histograms).GroupBy(histogram => LabelKey(histogram.Labels)).Select(sameLabels => sameLabels.Last()).ToArray();
        return first with { Samples = samples, Histograms = histograms };
    }

    /// <summary>
    ///     Builds a string that identifies a combination of labels, using separators that cannot occur in label names.
    /// </summary>
    private static string LabelKey(IReadOnlyList<KeyValuePair<string, string>> labels)
    {
        return string.Join(LabelSeparator, labels.Select(label => label.Key + LabelPairSeparator + label.Value));
    }

    /// <summary>
    ///     Everything measured by one instrument.
    /// </summary>
    private sealed class InstrumentState
    {
        private readonly Instrument _instrument;
        private readonly IReadOnlyList<double> _bounds;
        private readonly object _gate = new();
        private readonly Dictionary<string, Series> _series = new(StringComparer.Ordinal);

        /// <summary>
        ///     Creates the state of an instrument.
        /// </summary>
        /// <param name="instrument">The instrument that is measured.</param>
        /// <param name="type">How the instrument is exported.</param>
        /// <param name="bounds">The histogram bucket bounds, used only if <paramref name="type"/> is <see cref="MetricType.Histogram"/>.</param>
        public InstrumentState(Instrument instrument, MetricType type, IReadOnlyList<double> bounds)
        {
            _instrument = instrument;
            _bounds = bounds;
            Type = type;
        }

        /// <summary>
        ///     How the instrument is exported.
        /// </summary>
        public MetricType Type { get; }

        /// <summary>
        ///     Stores a measurement in the series of its labels. Gauges and counters keep the latest value, histograms count it into a bucket.
        /// </summary>
        /// <param name="value">The measured value.</param>
        /// <param name="tags">The tags of the measurement.</param>
        public void Record(double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var labels = ToLabels(tags);
            var key = LabelKey(labels);

            lock (_gate)
            {
                if (!_series.TryGetValue(key, out var series))
                {
                    series = new Series(labels, _bounds.Count + 1);
                    _series.Add(key, series);
                }

                if (Type == MetricType.Histogram)
                {
                    series.Observe(value, _bounds);
                }
                else
                {
                    series.Value = value;
                }
            }
        }

        /// <summary>
        ///     Drops all series, so that only what the next observation reports stays.
        /// </summary>
        public void Clear()
        {
            lock (_gate)
            {
                _series.Clear();
            }
        }

        /// <summary>
        ///     Takes a consistent copy of all series as a <see cref="MetricFamily"/>, ordered by labels so that the output is stable.
        /// </summary>
        public MetricFamily ToFamily()
        {
            var unit = _instrument.Unit;
            var name = PrometheusNames.Metric(_instrument.Name, unit, Type);
            var samples = Array.Empty<MetricSample>();
            var histograms = Array.Empty<HistogramSample>();

            lock (_gate)
            {
                var ordered = _series.Values.OrderBy(series => LabelKey(series.Labels), StringComparer.Ordinal);

                if (Type == MetricType.Histogram)
                {
                    histograms = ordered.Select(series => series.ToHistogram(_bounds)).ToArray();
                }
                else
                {
                    samples = ordered.Select(series => new MetricSample(series.Labels, series.Value)).ToArray();
                }
            }

            return new MetricFamily(name, _instrument.Name, Type, unit ?? string.Empty, _instrument.Description ?? string.Empty, samples, histograms);
        }

        /// <summary>
        ///     Converts tags to Prometheus labels, sorted by name so that the same tags in a different order map to one series.
        /// </summary>
        private static KeyValuePair<string, string>[] ToLabels(ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var labels = new KeyValuePair<string, string>[tags.Length];
            for (var index = 0; index < tags.Length; index++)
            {
                labels[index] = new KeyValuePair<string, string>(PrometheusNames.Label(tags[index].Key), Format(tags[index].Value));
            }

            Array.Sort(labels, (left, right) => string.CompareOrdinal(left.Key, right.Key));
            return labels;
        }

        /// <summary>
        ///     Formats a tag value culture independently.
        /// </summary>
        private static string Format(object? value)
        {
            return value switch
            {
                null => string.Empty,
                bool flag => flag ? "true" : "false",
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString() ?? string.Empty
            };
        }
    }

    /// <summary>
    ///     The value, or the distribution, of one combination of labels.
    /// </summary>
    private sealed class Series
    {
        private readonly long[] _buckets;

        /// <summary>
        ///     Creates an empty series.
        /// </summary>
        /// <param name="labels">The labels, sorted by name.</param>
        /// <param name="bucketCount">The amount of buckets, which is one more than there are bounds for the overflow bucket.</param>
        public Series(KeyValuePair<string, string>[] labels, int bucketCount)
        {
            Labels = labels;
            _buckets = new long[bucketCount];
        }

        /// <summary>
        ///     The labels, sorted by name.
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> Labels { get; }

        /// <summary>
        ///     The latest value of a gauge or counter.
        /// </summary>
        public double Value { get; set; }

        private double Sum { get; set; }

        private long Count { get; set; }

        /// <summary>
        ///     Counts a value into the first bucket whose bound it does not exceed, or into the overflow bucket.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="bounds">The upper bounds in ascending order.</param>
        public void Observe(double value, IReadOnlyList<double> bounds)
        {
            var index = 0;
            while (index < bounds.Count && value > bounds[index])
            {
                index++;
            }

            _buckets[index]++;
            Sum += value;
            Count++;
        }

        /// <summary>
        ///     Converts the buckets into the cumulative form Prometheus expects.
        /// </summary>
        /// <param name="bounds">The upper bounds in ascending order.</param>
        public HistogramSample ToHistogram(IReadOnlyList<double> bounds)
        {
            var cumulative = new long[_buckets.Length];
            var running = 0L;
            for (var index = 0; index < _buckets.Length; index++)
            {
                running += _buckets[index];
                cumulative[index] = running;
            }

            return new HistogramSample(Labels, bounds, cumulative, Sum, Count);
        }
    }
}
