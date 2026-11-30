using System.Diagnostics.Metrics;
using Arch.Core;
using Arch.Extended.Inspector.Monitoring;
using Arch.Extended.Inspector.Prometheus;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class PrometheusNamesTests
{
    [TestCase("arch.world.entities", "{entity}", MetricType.Gauge, "arch_world_entities")]
    [TestCase("arch.world.memory.allocated", "By", MetricType.Gauge, "arch_world_memory_allocated_bytes")]
    [TestCase("arch.world.chunk.fill_ratio", "1", MetricType.Gauge, "arch_world_chunk_fill_ratio")]
    [TestCase("arch.trace.thread.utilization", "1", MetricType.Gauge, "arch_trace_thread_utilization_ratio")]
    [TestCase("arch.world.structural_changes", "{change}", MetricType.Counter, "arch_world_structural_changes_total")]
    [TestCase("arch.world.structural_changes.rate", "{change}/s", MetricType.Gauge, "arch_world_structural_changes_rate_per_second")]
    [TestCase("arch.system.duration", "s", MetricType.Histogram, "arch_system_duration_seconds")]
    [TestCase("requests_total", null, MetricType.Counter, "requests_total")]
    [TestCase("9lives", null, MetricType.Gauge, "_9lives")]
    [TestCase("app/cache hits", "", MetricType.Gauge, "app_cache_hits")]
    public void CreatesTheMetricName(string instrument, string? unit, MetricType type, string expected)
    {
        Assert.That(PrometheusNames.Metric(instrument, unit, type), Is.EqualTo(expected));
    }

    [TestCase("arch.system.name", "arch_system_name")]
    [TestCase("thread", "thread")]
    [TestCase("a-b c", "a_b_c")]
    public void CreatesTheLabelName(string tag, string expected)
    {
        Assert.That(PrometheusNames.Label(tag), Is.EqualTo(expected));
    }
}

[TestFixture]
internal sealed class PrometheusTextFormatTests
{
    private static KeyValuePair<string, string>[] Labels(params (string Key, string Value)[] labels)
    {
        return labels.Select(label => new KeyValuePair<string, string>(label.Key, label.Value)).ToArray();
    }

    [Test]
    public void WritesHelpTypeAndSamples()
    {
        var family = new MetricFamily(
            "arch_world_entities",
            "arch.world.entities",
            MetricType.Gauge,
            "{entity}",
            "The amount of entities.",
            new[] { new MetricSample(Labels(("arch_world_id", "1")), 42) },
            Array.Empty<HistogramSample>());

        var text = PrometheusTextFormat.ToText(new[] { family });

        Assert.That(text, Is.EqualTo("# HELP arch_world_entities The amount of entities.\n# TYPE arch_world_entities gauge\narch_world_entities{arch_world_id=\"1\"} 42\n"));
    }

    [Test]
    public void WritesSamplesWithoutLabelsWithoutBraces()
    {
        var family = new MetricFamily("up", "up", MetricType.Counter, "", "x", new[] { new MetricSample(Array.Empty<KeyValuePair<string, string>>(), 1.5) }, Array.Empty<HistogramSample>());

        Assert.That(PrometheusTextFormat.ToText(new[] { family }), Does.Contain("\nup 1.5\n"));
    }

    [Test]
    public void EscapesLabelValuesAndHelp()
    {
        var family = new MetricFamily(
            "m",
            "m",
            MetricType.Gauge,
            "",
            "line one\nline two \\ end",
            new[] { new MetricSample(Labels(("name", "a \"quoted\" \\ value\nnext")), 1) },
            Array.Empty<HistogramSample>());

        var text = PrometheusTextFormat.ToText(new[] { family });

        Assert.That(text, Does.Contain("# HELP m line one\\nline two \\\\ end\n"));
        Assert.That(text, Does.Contain("m{name=\"a \\\"quoted\\\" \\\\ value\\nnext\"} 1\n"));
    }

    [Test]
    public void WritesHistogramsAsBucketsSumAndCount()
    {
        var histogram = new HistogramSample(Labels(("system", "Move")), new[] { 0.001, 0.01 }, new long[] { 1, 3, 4 }, 0.0306, 4);
        var family = new MetricFamily("d_seconds", "d", MetricType.Histogram, "s", "Durations.", Array.Empty<MetricSample>(), new[] { histogram });

        var lines = PrometheusTextFormat.ToText(new[] { family }).Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.That(lines, Is.EqualTo(new[]
        {
            "# HELP d_seconds Durations.",
            "# TYPE d_seconds histogram",
            "d_seconds_bucket{system=\"Move\",le=\"0.001\"} 1",
            "d_seconds_bucket{system=\"Move\",le=\"0.01\"} 3",
            "d_seconds_bucket{system=\"Move\",le=\"+Inf\"} 4",
            "d_seconds_sum{system=\"Move\"} 0.0306",
            "d_seconds_count{system=\"Move\"} 4"
        }));
    }

    [Test]
    public void LeavesOutMetricsWithoutValues()
    {
        var empty = new MetricFamily("empty", "empty", MetricType.Gauge, "", "x", Array.Empty<MetricSample>(), Array.Empty<HistogramSample>());

        Assert.That(PrometheusTextFormat.ToText(new[] { empty }), Is.Empty);
    }

    [TestCase(double.NaN, "NaN")]
    [TestCase(double.PositiveInfinity, "+Inf")]
    [TestCase(double.NegativeInfinity, "-Inf")]
    public void WritesSpecialNumbersTheWayPrometheusReadsThem(double value, string expected)
    {
        var family = new MetricFamily("m", "m", MetricType.Gauge, "", "x", new[] { new MetricSample(Array.Empty<KeyValuePair<string, string>>(), value) }, Array.Empty<HistogramSample>());

        Assert.That(PrometheusTextFormat.ToText(new[] { family }), Does.EndWith($"m {expected}\n"));
    }
}

[TestFixture]
internal sealed class PrometheusExporterTests
{
    private Meter _meter = null!;
    private PrometheusExporter _exporter = null!;

    [SetUp]
    public void SetUp()
    {
        _meter = new Meter($"test.exporter.{Guid.NewGuid():N}");
        _exporter = new PrometheusExporter(_meter.Name);
    }

    [TearDown]
    public void TearDown()
    {
        _exporter.Dispose();
        _meter.Dispose();
    }

    [Test]
    public void ReadsObservableGaugesWhenCollected()
    {
        var entities = 10;
        _meter.CreateObservableGauge("test.entities", () => new Measurement<int>(entities, new KeyValuePair<string, object?>("world.id", 3)), "{entity}", "How many.");

        var first = _exporter.Collect().Single();
        entities = 25;
        var second = _exporter.Collect().Single();

        Assert.That(first.Name, Is.EqualTo("test_entities"));
        Assert.That(first.SourceName, Is.EqualTo("test.entities"));
        Assert.That(first.Type, Is.EqualTo(MetricType.Gauge));
        Assert.That(first.Description, Is.EqualTo("How many."));
        Assert.That(first.Samples.Single().Labels, Is.EqualTo(new[] { new KeyValuePair<string, string>("world_id", "3") }));
        Assert.That(first.Samples.Single().Value, Is.EqualTo(10));
        Assert.That(second.Samples.Single().Value, Is.EqualTo(25));
    }

    [Test]
    public void ExportsObservableCountersWithTheTotalSuffix()
    {
        _meter.CreateObservableCounter("test.changes", () => 7L, "{change}");

        var family = _exporter.Collect().Single();

        Assert.That(family.Name, Is.EqualTo("test_changes_total"));
        Assert.That(family.Type, Is.EqualTo(MetricType.Counter));
        Assert.That(family.Samples.Single().Value, Is.EqualTo(7));
    }

    [Test]
    public void DropsSeriesThatAreNotReportedAnymore()
    {
        var labels = new[] { "a", "b" };
        _meter.CreateObservableGauge("test.series", () => labels.Select(label => new Measurement<int>(1, new KeyValuePair<string, object?>("name", label))));

        var before = _exporter.Collect().Single().Samples.Select(sample => sample.Labels[0].Value);
        labels = new[] { "b" };
        var after = _exporter.Collect().Single().Samples.Select(sample => sample.Labels[0].Value);

        Assert.That(before, Is.EqualTo(new[] { "a", "b" }));
        Assert.That(after, Is.EqualTo(new[] { "b" }));
    }

    [Test]
    public void CollectsHistogramsCumulatively()
    {
        var histogram = _meter.CreateHistogram<double>("test.duration", "s", "Durations.");
        var system = new KeyValuePair<string, object?>("system", "Move");

        histogram.Record(0.0004, system);
        histogram.Record(0.002, system);
        histogram.Record(0.002, system);
        histogram.Record(5, system);
        var family = _exporter.Collect().Single();
        var sample = family.Histograms.Single();

        Assert.That(family.Name, Is.EqualTo("test_duration_seconds"));
        Assert.That(family.Type, Is.EqualTo(MetricType.Histogram));
        Assert.That(sample.Count, Is.EqualTo(4));
        Assert.That(sample.Sum, Is.EqualTo(5.0044).Within(1e-9));
        Assert.That(sample.CumulativeCounts, Has.Count.EqualTo(PrometheusExporter.DefaultDurationBounds.Count + 1));
        Assert.That(sample.CumulativeCounts, Is.Ordered);
        Assert.That(sample.CumulativeCounts[Array.IndexOf(PrometheusExporter.DefaultDurationBounds.ToArray(), 0.0005)], Is.EqualTo(1));
        Assert.That(sample.CumulativeCounts[Array.IndexOf(PrometheusExporter.DefaultDurationBounds.ToArray(), 0.0025)], Is.EqualTo(3));
        Assert.That(sample.CumulativeCounts[^1], Is.EqualTo(4));
    }

    [Test]
    public void KeepsHistogramsOfDifferentLabelsApart()
    {
        var histogram = _meter.CreateHistogram<double>("test.duration", "s");

        histogram.Record(0.001, new KeyValuePair<string, object?>("system", "Move"));
        histogram.Record(0.001, new KeyValuePair<string, object?>("system", "Draw"));
        histogram.Record(0.001, new KeyValuePair<string, object?>("system", "Draw"));
        var counts = _exporter.Collect().Single().Histograms.ToDictionary(sample => sample.Labels[0].Value, sample => sample.Count);

        Assert.That(counts, Is.EqualTo(new Dictionary<string, long> { ["Move"] = 1, ["Draw"] = 2 }));
    }

    [Test]
    public void ReportsLabelsInAlphabeticalOrderWhateverTheOrderOfTheTags()
    {
        var histogram = _meter.CreateHistogram<double>("test.duration", "s");

        histogram.Record(1, new KeyValuePair<string, object?>("b", "2"), new KeyValuePair<string, object?>("a", "1"));
        histogram.Record(1, new KeyValuePair<string, object?>("a", "1"), new KeyValuePair<string, object?>("b", "2"));
        var sample = _exporter.Collect().Single().Histograms.Single();

        Assert.That(sample.Labels.Select(label => label.Key), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(sample.Count, Is.EqualTo(2));
    }

    [Test]
    public void PicksUpInstrumentsCreatedLater()
    {
        Assert.That(_exporter.Collect(), Is.Empty);

        _meter.CreateObservableGauge("test.late", () => 1);

        Assert.That(_exporter.Collect().Select(family => family.Name), Is.EqualTo(new[] { "test_late" }));
    }

    [Test]
    public void ForgetsInstrumentsOfAMeterThatWasDisposed()
    {
        _meter.CreateObservableGauge("test.gone", () => 1);
        Assert.That(_exporter.Collect(), Has.Count.EqualTo(1));

        _meter.Dispose();

        Assert.That(_exporter.Collect(), Is.Empty);
    }

    [Test]
    public void IgnoresOtherMetersAndOtherKindsOfInstruments()
    {
        using var other = new Meter($"test.other.{Guid.NewGuid():N}");
        other.CreateObservableGauge("test.foreign", () => 1);
        _meter.CreateCounter<int>("test.counter").Add(1);

        Assert.That(_exporter.Collect(), Is.Empty);
    }

    [Test]
    public void MergesTheSameInstrumentOfTwoMeters()
    {
        using var twin = new Meter(_meter.Name);
        _meter.CreateObservableGauge("test.shared", () => new Measurement<int>(1, new KeyValuePair<string, object?>("part", "a")));
        twin.CreateObservableGauge("test.shared", () => new Measurement<int>(2, new KeyValuePair<string, object?>("part", "b")));

        var family = _exporter.Collect().Single();

        Assert.That(family.Samples.Select(sample => sample.Labels[0].Value), Is.EquivalentTo(new[] { "a", "b" }));
    }

    [Test]
    public void RendersTheTextFormat()
    {
        _meter.CreateObservableGauge("test.entities", () => 5, "{entity}", "How many.");

        Assert.That(_exporter.CollectText(), Is.EqualTo("# HELP test_entities How many.\n# TYPE test_entities gauge\ntest_entities 5\n"));
    }

    [Test]
    public void SurvivesRecordingWhileCollecting()
    {
        var histogram = _meter.CreateHistogram<double>("test.duration", "s");
        _meter.CreateObservableGauge("test.value", () => 1);
        using var stop = new CancellationTokenSource();
        var recorded = 0L;

        var writers = Enumerable.Range(0, 3).Select(_ => new Thread(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                histogram.Record(0.001, new KeyValuePair<string, object?>("system", "Move"));
                Interlocked.Increment(ref recorded);
            }
        })).ToArray();
        foreach (var writer in writers)
        {
            writer.Start();
        }

        for (var scrape = 0; scrape < 50; scrape++)
        {
            var sample = _exporter.Collect().Single(family => family.Type == MetricType.Histogram).Histograms.Single();
            Assert.That(sample.CumulativeCounts[^1], Is.EqualTo(sample.Count), "buckets and count are consistent");
        }

        stop.Cancel();
        foreach (var writer in writers)
        {
            writer.Join();
        }

        var final = _exporter.Collect().Single(family => family.Type == MetricType.Histogram).Histograms.Single();
        Assert.That(final.Count, Is.EqualTo(Interlocked.Read(ref recorded)));
    }

    [Test]
    public void ExportsTheMetricsOfTheInspector()
    {
        using var world = World.Create();
        world.Create(new Position());
        var monitor = new WorldMonitor(world);
        monitor.Refresh();
        using var metrics = new WorldMetrics(monitor);
        using var inspectorExporter = new PrometheusExporter();

        var names = inspectorExporter.Collect().Select(family => family.Name).ToArray();

        Assert.That(names, Is.SupersetOf(new[]
        {
            "arch_world_entities",
            "arch_world_memory_allocated_bytes",
            "arch_world_chunk_fill_ratio",
            "arch_world_structural_changes_total",
            "arch_advisor_findings"
        }));
        Assert.That(inspectorExporter.CollectText(), Does.Contain($"arch_world_entities{{arch_world_id=\"{world.Id}\"}} 1\n"));
    }
}
