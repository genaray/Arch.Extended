using System.Text.Json;
using System.Text.Json.Nodes;

namespace Arch.Extended.Inspector.Web;

/// <summary>
///     The <see cref="GrafanaDashboard"/> class
///     creates a Grafana dashboard for the metrics the inspector exports, ready to be imported.
/// </summary>
/// <remarks>
///     The dashboard reads from a Prometheus data source which scrapes the <c>/metrics</c> endpoint of the <see cref="InspectorServer"/>.
///     Grafana asks which data source to use when the file is imported.
/// </remarks>
public static class GrafanaDashboard
{
    private const string DataSourceInput = "DS_PROMETHEUS";
    private const int GridWidth = 24;
    private const int StatHeight = 4;
    private const int SeriesHeight = 8;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>
    ///     Creates the dashboard.
    /// </summary>
    /// <returns>The JSON that Grafana imports.</returns>
    public static string Create()
    {
        var panels = new JsonArray();
        var id = 1;

        foreach (var panel in StatPanels(ref id).Concat(SeriesPanels(ref id)))
        {
            panels.Add(panel);
        }

        var dashboard = new JsonObject
        {
            ["__inputs"] = new JsonArray(new JsonObject
            {
                ["name"] = DataSourceInput,
                ["label"] = "Prometheus",
                ["description"] = "The Prometheus that scrapes the /metrics endpoint of the inspector.",
                ["type"] = "datasource",
                ["pluginId"] = "prometheus",
                ["pluginName"] = "Prometheus"
            }),
            ["uid"] = "arch-inspector",
            ["title"] = "Arch Inspector",
            ["description"] = "World, systems and threads of a game that uses Arch.",
            ["tags"] = new JsonArray("arch", "ecs", "game"),
            ["schemaVersion"] = 39,
            ["editable"] = true,
            ["refresh"] = "5s",
            ["time"] = new JsonObject { ["from"] = "now-15m", ["to"] = "now" },
            ["timezone"] = "browser",
            ["templating"] = new JsonObject { ["list"] = new JsonArray(PhaseVariable()) },
            ["panels"] = panels
        };

        return dashboard.ToJsonString(Options);
    }

    /// <summary>
    ///     The row of numbers on top. Ids are handed out in the order the panels are created.
    /// </summary>
    private static IEnumerable<JsonObject> StatPanels(ref int id)
    {
        return new[]
        {
            Stat(id++, "Entities", "sum(arch_world_entities)", "short", 0, 0),
            Stat(id++, "Memory allocated", "sum(arch_world_memory_allocated_bytes)", "bytes", 6, 0),
            Stat(id++, "Structural changes per second", "sum(rate(arch_world_structural_changes_total[1m]))", "ops", 12, 0),
            Stat(id++, "Advisor warnings", "sum(arch_advisor_findings{severity=\"warning\"})", "short", 18, 0, warnAbove: 1)
        };
    }

    /// <summary>
    ///     The charts below the numbers, two per row.
    /// </summary>
    private static IEnumerable<JsonObject> SeriesPanels(ref int id)
    {
        return new[]
        {
            Series(id++, "System time, 95th percentile", "s", 0, 4,
                ("histogram_quantile(0.95, sum by (le, arch_system_name) (rate(arch_system_duration_seconds_bucket{arch_system_phase=\"$phase\"}[1m])))", "{{arch_system_name}}")),
            Series(id++, "System time, mean", "s", 12, 4,
                ("sum by (arch_system_name) (rate(arch_system_duration_seconds_sum{arch_system_phase=\"$phase\"}[1m])) / sum by (arch_system_name) (rate(arch_system_duration_seconds_count{arch_system_phase=\"$phase\"}[1m]))", "{{arch_system_name}}")),
            Series(id++, "Memory", "bytes", 0, 12,
                ("sum(arch_world_memory_allocated_bytes)", "allocated"),
                ("sum(arch_world_memory_used_bytes)", "used")),
            Series(id++, "Memory by component", "bytes", 12, 12, stacked: true, queries:
                ("sum by (component) (arch_component_memory_allocated_bytes)", "{{component}}")),
            Series(id++, "Entities, archetypes and chunks", "short", 0, 20,
                ("sum(arch_world_entities)", "entities"),
                ("sum(arch_world_archetypes)", "archetypes"),
                ("sum(arch_world_chunks)", "chunks")),
            Series(id++, "Structural changes per second", "ops", 12, 20,
                ("sum(rate(arch_world_structural_changes_total[1m]))", "changes")),
            Series(id++, "Thread utilization", "percentunit", 0, 28,
                ("arch_trace_thread_utilization_ratio", "{{thread}}")),
            Series(id++, "Parallelism and load imbalance", "short", 12, 28,
                ("avg(arch_trace_parallelism)", "threads busy on average"),
                ("avg(arch_trace_load_imbalance_ratio)", "load imbalance")),
            Series(id++, "Advisor findings", "short", 0, 36,
                ("sum by (severity) (arch_advisor_findings)", "{{severity}}"))
        };
    }

    /// <summary>
    ///     A single number with a sparkline. Turns orange above <paramref name="warnAbove"/>, if given.
    /// </summary>
    private static JsonObject Stat(int id, string title, string expression, string unit, int x, int y, double? warnAbove = null)
    {
        var steps = new JsonArray(new JsonObject { ["color"] = "green", ["value"] = null });
        if (warnAbove is { } threshold)
        {
            steps.Add(new JsonObject { ["color"] = "orange", ["value"] = threshold });
        }

        return new JsonObject
        {
            ["id"] = id,
            ["type"] = "stat",
            ["title"] = title,
            ["datasource"] = DataSource(),
            ["gridPos"] = GridPosition(x, y, GridWidth / 4, StatHeight),
            ["targets"] = new JsonArray(Target(expression, string.Empty, 0)),
            ["fieldConfig"] = new JsonObject
            {
                ["defaults"] = new JsonObject
                {
                    ["unit"] = unit,
                    ["thresholds"] = new JsonObject { ["mode"] = "absolute", ["steps"] = steps }
                },
                ["overrides"] = new JsonArray()
            },
            ["options"] = new JsonObject { ["colorMode"] = "value", ["graphMode"] = "area", ["reduceOptions"] = new JsonObject { ["calcs"] = new JsonArray("lastNotNull") } }
        };
    }

    /// <summary>
    ///     A chart that is not stacked.
    /// </summary>
    private static JsonObject Series(int id, string title, string unit, int x, int y, params (string Expression, string Legend)[] queries)
    {
        return Series(id, title, unit, x, y, false, queries);
    }

    /// <summary>
    ///     A chart with a legend table, which shows the last and the highest value of each line.
    /// </summary>
    private static JsonObject Series(int id, string title, string unit, int x, int y, bool stacked, params (string Expression, string Legend)[] queries)
    {
        var targets = new JsonArray();
        for (var index = 0; index < queries.Length; index++)
        {
            targets.Add(Target(queries[index].Expression, queries[index].Legend, index));
        }

        return new JsonObject
        {
            ["id"] = id,
            ["type"] = "timeseries",
            ["title"] = title,
            ["datasource"] = DataSource(),
            ["gridPos"] = GridPosition(x, y, GridWidth / 2, SeriesHeight),
            ["targets"] = targets,
            ["fieldConfig"] = new JsonObject
            {
                ["defaults"] = new JsonObject
                {
                    ["unit"] = unit,
                    ["custom"] = new JsonObject
                    {
                        ["lineWidth"] = 1,
                        ["fillOpacity"] = stacked ? 40 : 10,
                        ["stacking"] = new JsonObject { ["mode"] = stacked ? "normal" : "none" }
                    }
                },
                ["overrides"] = new JsonArray()
            },
            ["options"] = new JsonObject
            {
                ["legend"] = new JsonObject { ["displayMode"] = "table", ["placement"] = "bottom", ["calcs"] = new JsonArray("lastNotNull", "max") },
                ["tooltip"] = new JsonObject { ["mode"] = "multi" }
            }
        };
    }

    /// <summary>
    ///     One query of a panel, with the text its legend shows for each series. Grafana wants the <c>refId</c> of the queries of a panel to differ: A, B, C and so on.
    /// </summary>
    private static JsonObject Target(string expression, string legend, int index)
    {
        return new JsonObject
        {
            ["datasource"] = DataSource(),
            ["expr"] = expression,
            ["legendFormat"] = legend,
            ["refId"] = ((char)('A' + index)).ToString()
        };
    }

    /// <summary>
    ///     The drop-down that picks which phase of the systems the time charts show.
    /// </summary>
    private static JsonObject PhaseVariable()
    {
        return new JsonObject
        {
            ["name"] = "phase",
            ["label"] = "Phase",
            ["type"] = "custom",
            ["query"] = "BeforeUpdate,Update,AfterUpdate",
            ["current"] = new JsonObject { ["text"] = "Update", ["value"] = "Update" },
            ["options"] = new JsonArray(),
            ["includeAll"] = false,
            ["multi"] = false
        };
    }

    /// <summary>
    ///     Points a panel at the data source that is chosen on import.
    /// </summary>
    private static JsonObject DataSource()
    {
        return new JsonObject { ["type"] = "prometheus", ["uid"] = "${" + DataSourceInput + "}" };
    }

    /// <summary>
    ///     Places a panel on the 24 column grid of Grafana.
    /// </summary>
    private static JsonObject GridPosition(int x, int y, int width, int height)
    {
        return new JsonObject { ["x"] = x, ["y"] = y, ["w"] = width, ["h"] = height };
    }
}
