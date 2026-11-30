using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arch.Extended.Inspector.Prometheus;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Web.Tests;

[TestFixture]
internal sealed class MetricsEndpointTests
{
    private TestWorld _game = null!;
    private InspectorServer _server = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _game = new TestWorld(publishMetrics: true);
        _server = new InspectorServer(_game.Session, new InspectorServerOptions { Url = "http://127.0.0.1:0" });
        _server.Start();
        _client = new HttpClient { BaseAddress = new Uri(_server.Url) };
        _game.RunFramesAndCapture();
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _server.Dispose();
        _game.Dispose();
    }

    [Test]
    public async Task ServesThePrometheusTextFormat()
    {
        var response = await _client.GetAsync("/metrics");
        var text = await response.Content.ReadAsStringAsync();

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.ToString(), Does.StartWith("text/plain; version=0.0.4"));
        Assert.That(text, Does.Contain("# TYPE arch_world_entities gauge"));
        Assert.That(text, Does.Contain($"arch_world_entities{{arch_world_id=\"{_game.World.Id}\"}} 301"));
        Assert.That(text, Does.Contain("# TYPE arch_world_structural_changes_total counter"));
    }

    [Test]
    public async Task ExportsTheSystemDurationsAsAHistogram()
    {
        _game.RunFramesAndCapture(10);

        var text = await _client.GetStringAsync("/metrics");

        Assert.That(text, Does.Contain("# TYPE arch_system_duration_seconds histogram"));
        Assert.That(text, Does.Contain("arch_system_duration_seconds_bucket{arch_system_name=\"MoveSystem\",arch_system_phase=\"Update\",le=\"+Inf\"}"));
        Assert.That(text, Does.Contain("arch_system_duration_seconds_count{arch_system_name=\"MoveSystem\",arch_system_phase=\"Update\"}"));
    }

    [Test]
    public async Task ServesTheSameMetricsAsJson()
    {
        _game.RunFramesAndCapture(10);

        using var document = JsonDocument.Parse(await _client.GetStringAsync("/api/metrics"));
        var metrics = document.RootElement.GetProperty("metrics").EnumerateArray().ToDictionary(item => item.GetProperty("name").GetString()!);

        Assert.That(document.RootElement.GetProperty("meter").GetString(), Is.EqualTo("Arch.Extended.Inspector"));
        Assert.That(metrics["arch_world_memory_allocated_bytes"].GetProperty("type").GetString(), Is.EqualTo("gauge"));
        Assert.That(metrics["arch_world_memory_allocated_bytes"].GetProperty("unit").GetString(), Is.EqualTo("By"));
        Assert.That(metrics["arch_world_memory_allocated_bytes"].GetProperty("sourceName").GetString(), Is.EqualTo("arch.world.memory.allocated"));
        Assert.That(metrics["arch_world_structural_changes_total"].GetProperty("type").GetString(), Is.EqualTo("counter"));

        var duration = metrics["arch_system_duration_seconds"];
        Assert.That(duration.GetProperty("type").GetString(), Is.EqualTo("histogram"));
        var series = duration.GetProperty("series").EnumerateArray().First();
        Assert.That(series.GetProperty("count").GetInt64(), Is.GreaterThan(0));
        Assert.That(series.GetProperty("labels").GetProperty("arch_system_name").GetString(), Is.Not.Empty);
    }

    [Test]
    public async Task ServesAGrafanaDashboardAsDownload()
    {
        var response = await _client.GetAsync("/api/grafana-dashboard.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(document.RootElement.GetProperty("title").GetString(), Is.EqualTo("Arch Inspector"));
        Assert.That(document.RootElement.GetProperty("panels").GetArrayLength(), Is.GreaterThan(5));
    }

    [Test]
    public async Task EveryMetricTheDashboardAsksForIsExported()
    {
        _game.RunFramesAndCapture(10);
        var exported = (await ExportedNamesAsync()).ToHashSet();

        var asked = DashboardExpressions().SelectMany(MetricsIn).ToHashSet();

        Assert.That(asked, Is.Not.Empty);
        Assert.That(asked.Where(name => !exported.Contains(name)), Is.Empty, "the dashboard queries metrics the inspector does not export");
    }

    private async Task<IEnumerable<string>> ExportedNamesAsync()
    {
        using var document = JsonDocument.Parse(await _client.GetStringAsync("/api/metrics"));
        return document.RootElement.GetProperty("metrics").EnumerateArray()
            .SelectMany(item =>
            {
                var name = item.GetProperty("name").GetString()!;
                return item.GetProperty("type").GetString() == "histogram"
                    ? new[] { name + "_bucket", name + "_sum", name + "_count" }
                    : new[] { name };
            })
            .ToArray();
    }

    private static IEnumerable<string> DashboardExpressions()
    {
        using var document = JsonDocument.Parse(GrafanaDashboard.Create());
        return document.RootElement.GetProperty("panels").EnumerateArray()
            .SelectMany(panel => panel.GetProperty("targets").EnumerateArray())
            .Select(target => target.GetProperty("expr").GetString()!)
            .ToArray();
    }

    /// <summary>
    ///     Finds the metric names in a PromQL expression, without the label matchers and the label lists of <c>by</c>.
    /// </summary>
    private static IEnumerable<string> MetricsIn(string expression)
    {
        var withoutLabels = Regex.Replace(Regex.Replace(expression, @"\{[^}]*\}", string.Empty), @"by\s*\([^)]*\)", string.Empty);
        return Regex.Matches(withoutLabels, @"\barch_[a-z0-9_]+").Select(match => match.Value);
    }
}

[TestFixture]
internal sealed class GrafanaDashboardTests
{
    [Test]
    public void IsValidJsonWithUniquePanelIdsInsideTheGrid()
    {
        using var document = JsonDocument.Parse(GrafanaDashboard.Create());
        var panels = document.RootElement.GetProperty("panels").EnumerateArray().ToArray();

        Assert.That(panels.Select(panel => panel.GetProperty("id").GetInt32()), Is.Unique);
        foreach (var panel in panels)
        {
            var grid = panel.GetProperty("gridPos");
            Assert.That(grid.GetProperty("x").GetInt32() + grid.GetProperty("w").GetInt32(), Is.LessThanOrEqualTo(24), panel.GetProperty("title").GetString());
        }
    }

    [Test]
    public void GivesTheQueriesOfAPanelDifferentReferences()
    {
        using var document = JsonDocument.Parse(GrafanaDashboard.Create());

        foreach (var panel in document.RootElement.GetProperty("panels").EnumerateArray())
        {
            var references = panel.GetProperty("targets").EnumerateArray().Select(target => target.GetProperty("refId").GetString());
            Assert.That(references, Is.Unique, panel.GetProperty("title").GetString());
        }
    }

    [Test]
    public void AsksForTheDataSourceWhenImported()
    {
        using var document = JsonDocument.Parse(GrafanaDashboard.Create());

        var input = document.RootElement.GetProperty("__inputs")[0];

        Assert.That(input.GetProperty("type").GetString(), Is.EqualTo("datasource"));
        Assert.That(input.GetProperty("pluginId").GetString(), Is.EqualTo("prometheus"));
        Assert.That(GrafanaDashboard.Create(), Does.Contain("${DS_PROMETHEUS}"));
    }

    [Test]
    public void LetsTheUserPickThePhase()
    {
        using var document = JsonDocument.Parse(GrafanaDashboard.Create());

        var variable = document.RootElement.GetProperty("templating").GetProperty("list")[0];

        Assert.That(variable.GetProperty("name").GetString(), Is.EqualTo("phase"));
        Assert.That(variable.GetProperty("query").GetString(), Is.EqualTo("BeforeUpdate,Update,AfterUpdate"));
    }
}
