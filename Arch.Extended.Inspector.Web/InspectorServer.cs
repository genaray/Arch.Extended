using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Arch.Extended.Inspector.Entities;
using Arch.Extended.Inspector.Prometheus;
using Arch.Extended.Inspector.Systems;
using Arch.Extended.Inspector.Tracing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace Arch.Extended.Inspector.Web;

/// <summary>
///     The <see cref="InspectorServer"/> class
///     serves the dashboard of an inspector over HTTP, from inside of your game.
/// </summary>
/// <remarks>
///     <para>
///         It only reads the <see cref="InspectorState"/> a source published, so it never touches the world or the systems and costs your frame nothing.
///         The state is turned into JSON once for all clients, and a client that polls it with the <c>ETag</c> of the state it has gets <c>304</c> without a body until a new one is published.
///     </para>
///     <para>
///         <c>GET /</c> is the dashboard, <c>GET /api/state</c> the state as JSON and <c>GET /api/trace.json</c> the execution trace for <c>https://ui.perfetto.dev</c>.
///         <c>GET /api/entities</c> lists entities and <c>GET /api/entities/{id}/{version}</c> inspects one, both ask the game thread and need an <see cref="IEntitySource"/>.
///         <c>GET /metrics</c> serves the metrics in the Prometheus format, <c>GET /api/metrics</c> the same as JSON and <c>GET /api/grafana-dashboard.json</c> a Grafana dashboard for them.
///     </para>
///     <para>
///         How it fits together: <see cref="Start"/> builds a small web host and registers the routes. Every request first passes the host check and gets the cache header, then reaches its handler,
///         which are written below in the order of the routes. The handlers turn the state into the JSON contract with <see cref="StateMapper"/> and <see cref="MetricsMapper"/>,
///         or ask the <see cref="IEntitySource"/>, and the dashboard files come from <c>EmbeddedAssets</c> at the end of this file.
///     </para>
/// </remarks>
public sealed class InspectorServer : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly string[] LoopbackHosts = { "localhost", "127.0.0.1", "[::1]" };

    private static readonly byte[] NotReady = JsonSerializer.SerializeToUtf8Bytes(new { ready = false }, JsonOptions);

    private readonly IInspectorStateSource _source;
    private readonly IEntitySource? _entities;
    private readonly InspectorServerOptions _options;
    private readonly HashSet<string> _allowedHosts;
    private readonly EmbeddedAssets _assets = new();

    private WebApplication? _app;
    private PrometheusExporter? _exporter;
    private readonly object _cacheLock = new();
    private CachedState? _cache;

    /// <summary>
    ///     Creates a new <see cref="InspectorServer"/>. Call <see cref="Start"/> to make it listen.
    /// </summary>
    /// <param name="source">The <see cref="IInspectorStateSource"/> that publishes the state, for example an <see cref="InspectorSession{T}"/>.</param>
    /// <param name="options">The <see cref="InspectorServerOptions"/>, or <c>null</c> for the defaults.</param>
    /// <param name="entities">Where entities are listed and inspected, <c>null</c> to use <paramref name="source"/> if it is one. Without any the entity endpoints answer <c>501</c>.</param>
    public InspectorServer(IInspectorStateSource source, InspectorServerOptions? options = null, IEntitySource? entities = null)
    {
        _source = source;
        _entities = entities ?? source as IEntitySource;
        _options = options ?? new InspectorServerOptions();
        _allowedHosts = new HashSet<string>(
            _options.AllowedHosts ?? LoopbackHosts,
            StringComparer.OrdinalIgnoreCase);
        Url = _options.Url;
    }

    /// <summary>
    ///     The address the server listens on. After <see cref="Start"/> this is the real one, which matters if port <c>0</c> was asked for.
    /// </summary>
    public string Url { get; private set; }

    /// <summary>
    ///     Starts listening.
    /// </summary>
    /// <exception cref="InvalidOperationException">If the server was started already.</exception>
    public void Start()
    {
        if (_app is not null)
        {
            throw new InvalidOperationException("The server was started already.");
        }

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        var app = builder.Build();
        app.Urls.Add(_options.Url);
        app.Use(RejectUnknownHosts);
        app.Use(RequireRevalidation);
        app.MapGet("/api/state", GetState);
        app.MapGet("/api/trace.json", GetTrace);
        app.MapGet("/api/entities", GetEntities);
        app.MapGet("/api/entities/{id:int}/{version:int}", GetEntity);
        app.MapGet("/api/fields", GetFields);
        app.MapGet("/metrics", GetMetricsText);
        app.MapGet("/api/metrics", GetMetrics);
        app.MapGet("/api/grafana-dashboard.json", GetGrafanaDashboard);
        app.MapGet("/{**path}", GetAsset);

        _exporter = new PrometheusExporter();
        app.Start();
        _app = app;
        Url = app.Urls.First();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        var app = _app;
        _app = null;
        if (app is null)
        {
            return;
        }

        app.StopAsync().GetAwaiter().GetResult();
        app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _exporter?.Dispose();
        _exporter = null;
    }

    /// <summary>
    ///     Answers <c>403</c> to requests addressed to a host name that is not allowed, which stops DNS rebinding: a web page that points its own domain at the loopback address could otherwise read the dashboard.
    /// </summary>
    private async Task RejectUnknownHosts(HttpContext context, Func<Task> next)
    {
        if (_allowedHosts.Contains(context.Request.Host.Host) || _allowedHosts.Contains($"[{context.Request.Host.Host}]"))
        {
            await next();
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsync("The host is not allowed, see InspectorServerOptions.AllowedHosts.");
    }

    /// <summary>
    ///     The dashboard is part of the game and changes with it, so the browser has to ask again every time instead of showing the version of last week.
    ///     <c>no-cache</c> still lets it keep a copy and ask with the <c>ETag</c>, which <c>no-store</c> would forbid.
    /// </summary>
    private static Task RequireRevalidation(HttpContext context, Func<Task> next)
    {
        context.Response.Headers.CacheControl = "no-cache";
        return next();
    }

    /// <summary>
    ///     Serves the state as JSON with its <c>ETag</c>, or <c>304</c> without a body if the client already has this state. <c>{"ready":false}</c> as long as the source has none.
    /// </summary>
    private IResult GetState()
    {
        var state = _source.Latest;
        if (state is null)
        {
            return Results.Bytes(NotReady, "application/json");
        }

        var cached = GetCached(state);
        return Results.Bytes(cached.Json, "application/json", entityTag: cached.ETag);
    }

    /// <summary>
    ///     Serializes a state once and hands the same bytes and <c>ETag</c> to every client that asks while the state is the latest one.
    /// </summary>
    private CachedState GetCached(InspectorState state)
    {
        lock (_cacheLock)
        {
            if (_cache is null || !ReferenceEquals(_cache.State, state))
            {
                var json = JsonSerializer.SerializeToUtf8Bytes(StateMapper.Map(state, _options.MaxSpans), JsonOptions);
                _cache = new CachedState(state, json, new EntityTagHeaderValue($"\"{Guid.NewGuid():N}\""));
            }

            return _cache;
        }
    }

    /// <summary>
    ///     Serves the spans of the trace as a download for Perfetto, <c>503</c> as long as the source has no state.
    /// </summary>
    private IResult GetTrace()
    {
        var state = _source.Latest;
        if (state is null)
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        using var stream = new MemoryStream();
        ChromeTraceExporter.Write(state.Trace.Events, stream);
        return Results.Bytes(stream.ToArray(), "application/json", "arch-trace.json");
    }

    /// <summary>
    ///     Lists entities. The query string carries the filters: <c>with</c>, <c>any</c> and <c>without</c> take component names, <c>where</c> takes filters (see <see cref="ParseFilter"/>), <c>skip</c> and <c>take</c> page the result.
    /// </summary>
    private async Task<IResult> GetEntities(HttpRequest request)
    {
        if (_entities is null)
        {
            return NotAvailable();
        }

        var query = request.Query;
        var entityQuery = new EntityQuery(
            NamesOf(query["with"]),
            NamesOf(query["any"]),
            NamesOf(query["without"]),
            int.TryParse(query["skip"], out var skip) ? skip : 0,
            int.TryParse(query["take"], out var take) ? take : EntityQuery.DefaultTake,
            query["where"].Select(ParseFilter).OfType<ValueFilter>().ToArray());

        return await AskGame(async () => Results.Json(await _entities.QueryAsync(entityQuery), JsonOptions));
    }

    /// <summary>
    ///     The non-empty values of a query string parameter that may be given several times.
    /// </summary>
    private static string[] NamesOf(StringValues values)
    {
        return values.Where(name => !string.IsNullOrEmpty(name)).Select(name => name!).ToArray();
    }

    /// <summary>
    ///     A filter is written <c>Component|Field|operator|value</c>. The value is last because it is the part that may contain a bar.
    /// </summary>
    private static ValueFilter? ParseFilter(string? text)
    {
        var parts = (text ?? string.Empty).Split(new[] { '|' }, 4);
        return parts.Length == 4 ? new ValueFilter(parts[0], parts[1], parts[2], parts[3]) : null;
    }

    /// <summary>
    ///     Looks into one entity, <c>404</c> if it does not exist anymore.
    /// </summary>
    private async Task<IResult> GetEntity(int id, int version)
    {
        if (_entities is null)
        {
            return NotAvailable();
        }

        return await AskGame(async () =>
        {
            var details = await _entities.InspectAsync(id, version);
            return details is null
                ? Error("This entity does not exist anymore.", StatusCodes.Status404NotFound)
                : Results.Json(details, JsonOptions);
        });
    }

    /// <summary>
    ///     Lists the fields of a component that can be filtered by.
    /// </summary>
    private async Task<IResult> GetFields(HttpRequest request)
    {
        if (_entities is null)
        {
            return NotAvailable();
        }

        string component = request.Query["component"]!;
        return await AskGame(async () =>
        {
            var fields = await _entities.FieldsAsync(component);
            return fields is null
                ? Error("No entity has this component.", StatusCodes.Status404NotFound)
                : Results.Json(fields, JsonOptions);
        });
    }

    /// <summary>
    ///     The answer of the entity endpoints if the server has no <see cref="IEntitySource"/>.
    /// </summary>
    private static IResult NotAvailable()
    {
        return Error("This inspector has no entity source.", StatusCodes.Status501NotImplemented);
    }

    /// <summary>
    ///     An error as the dashboard expects it: a status code and a message in a field called <c>error</c>.
    /// </summary>
    private static IResult Error(string message, int statusCode)
    {
        return Results.Json(new { error = message }, JsonOptions, statusCode: statusCode);
    }

    /// <summary>
    ///     The game answers between two frames. If it does not, it is paused, hanging or gone, which the dashboard should say.
    /// </summary>
    private static async Task<IResult> AskGame(Func<Task<IResult>> ask)
    {
        try
        {
            return await ask();
        }
        catch (TimeoutException)
        {
            return Error("The game did not answer. Is it still running?", StatusCodes.Status504GatewayTimeout);
        }
        catch (ValueFilterException exception)
        {
            return Error(exception.Message, StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>
    ///     Serves the metrics in the text format Prometheus scrapes.
    /// </summary>
    private IResult GetMetricsText()
    {
        return Results.Text(_exporter!.CollectText(), PrometheusTextFormat.ContentType);
    }

    /// <summary>
    ///     Serves the metrics as JSON for the dashboard.
    /// </summary>
    private IResult GetMetrics()
    {
        return Results.Json(MetricsMapper.Map(_exporter!.Collect()), JsonOptions);
    }

    /// <summary>
    ///     Serves a Grafana dashboard for the metrics.
    /// </summary>
    private static IResult GetGrafanaDashboard()
    {
        return Results.Text(GrafanaDashboard.Create(), "application/json", Encoding.UTF8);
    }

    /// <summary>
    ///     Serves a file of the dashboard. This is the last route, so everything the API does not know ends up here.
    /// </summary>
    private IResult GetAsset(string? path)
    {
        var stream = _assets.Open(path ?? string.Empty, out var contentType);
        if (stream is null)
        {
            return Results.NotFound();
        }

        return Results.Stream(stream, contentType);
    }

    /// <summary>
    ///     The JSON of one state and the <c>ETag</c> that identifies it. The <c>ETag</c> is random instead of counted, so a client that remembers one from before a restart of the game never mistakes it for a current one.
    /// </summary>
    private sealed record CachedState(InspectorState State, byte[] Json, EntityTagHeaderValue ETag);
}

/// <summary>
///     The <see cref="InspectorServerOptions"/> class
///     configures an <see cref="InspectorServer"/>.
/// </summary>
public sealed class InspectorServerOptions
{
    /// <summary>
    ///     The address to listen on. Defaults to <c>http://localhost:5180</c>. Use port <c>0</c> to let the system pick a free one.
    /// </summary>
    /// <remarks>
    ///     The dashboard shows everything about your game and has no login. Keep it on a loopback address, or put it behind something that authenticates.
    /// </remarks>
    public string Url { get; set; } = "http://localhost:5180";

    /// <summary>
    ///     The host names a request may be addressed to, <c>null</c> for the loopback names <c>localhost</c>, <c>127.0.0.1</c> and <c>[::1]</c>.
    ///     Requests for other names are rejected, which keeps a web page that points its own domain at your machine from reading the dashboard.
    ///     Add your machine name here if you open the dashboard from another computer.
    /// </summary>
    public IReadOnlyCollection<string>? AllowedHosts { get; set; }

    /// <summary>
    ///     How many of the latest spans of the execution trace are sent to the dashboard. Defaults to 3000.
    /// </summary>
    public int MaxSpans { get; set; } = 3000;
}

/// <summary>
///     The <see cref="EmbeddedAssets"/> class
///     serves the files of the dashboard, which are embedded into the assembly, so the dashboard needs no build step and no files next to the game.
/// </summary>
internal sealed class EmbeddedAssets
{
    private const string Prefix = "wwwroot/";
    private const string StartPage = "index.html";

    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".woff2"] = "font/woff2",
        [".txt"] = "text/plain; charset=utf-8",
        [".json"] = "application/json"
    };

    private readonly Assembly _assembly = typeof(EmbeddedAssets).Assembly;
    private readonly Dictionary<string, string> _resources;

    /// <summary>
    ///     Creates a new <see cref="EmbeddedAssets"/>.
    /// </summary>
    public EmbeddedAssets()
    {
        _resources = _assembly
            .GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(name => Normalize(name.Substring(Prefix.Length)), name => name, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Opens an asset.
    /// </summary>
    /// <param name="path">The request path, for example <c>/app.js</c>. The root path gives the start page.</param>
    /// <param name="contentType">The content type of the asset.</param>
    /// <returns>The content, or <c>null</c> if there is no such asset.</returns>
    public Stream? Open(string path, out string contentType)
    {
        var name = Normalize(path);
        if (name.Length == 0)
        {
            name = StartPage;
        }

        contentType = ContentTypes.TryGetValue(Path.GetExtension(name), out var known) ? known : "application/octet-stream";
        return _resources.TryGetValue(name, out var resource) ? _assembly.GetManifestResourceStream(resource) : null;
    }

    /// <summary>
    ///     Unifies separators and drops the leading slash, so request paths and resource names compare equal.
    /// </summary>
    private static string Normalize(string path)
    {
        return path.Replace('\\', '/').TrimStart('/');
    }
}
