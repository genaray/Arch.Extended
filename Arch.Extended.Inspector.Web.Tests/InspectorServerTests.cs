using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Arch.Extended.Inspector.Systems;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Web.Tests;

[TestFixture]
internal sealed class InspectorServerTests
{
    private TestWorld _game = null!;
    private FixedSource _source = null!;
    private InspectorServer _server = null!;
    private HttpClient _client = null!;

    [SetUp]
    public void SetUp()
    {
        _game = new TestWorld();
        _source = new FixedSource();
        _server = new InspectorServer(_source, new InspectorServerOptions { Url = "http://127.0.0.1:0" });
        _server.Start();
        _client = new HttpClient { BaseAddress = new Uri(_server.Url) };
    }

    [TearDown]
    public void TearDown()
    {
        _client.Dispose();
        _server.Dispose();
        _game.Dispose();
    }

    [Test]
    public void ListensOnTheAddressItWasGiven()
    {
        Assert.That(_server.Url, Does.StartWith("http://127.0.0.1:"));
        Assert.That(_server.Url, Does.Not.EndWith(":0"));
    }

    [Test]
    public async Task SaysItIsNotReadyBeforeTheFirstState()
    {
        var response = await _client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.EqualTo("{\"ready\":false}"));
    }

    [Test]
    public async Task ServesTheStateAsJson()
    {
        _source.Latest = _game.RunFramesAndCapture();

        var response = await _client.GetAsync("/api/state");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/json"));
        Assert.That(document.RootElement.GetProperty("ready").GetBoolean(), Is.True);
        Assert.That(document.RootElement.GetProperty("world").GetProperty("entities").GetInt32(), Is.EqualTo(301));
        Assert.That(document.RootElement.GetProperty("systems").GetProperty("roots")[0].GetProperty("name").GetString(), Is.EqualTo("Update"));
    }

    [Test]
    public async Task ServesWhatTheSystemsOfAParallelGroupWaitFor()
    {
        var state = _game.RunFramesAndCapture();
        var parallel = new ParallelGroup<float>("Parallel", new MoveSystem(_game.World), new MoveSystem(_game.World));
        _source.Latest = state with { Systems = state.Systems with { Roots = new[] { SystemTree.Describe(parallel) } } };

        using var document = JsonDocument.Parse(await _client.GetStringAsync("/api/state"));

        var children = document.RootElement.GetProperty("systems").GetProperty("roots")[0].GetProperty("children");
        Assert.That(children[0].GetProperty("waitsFor").GetArrayLength(), Is.Zero);
        var wait = children[1].GetProperty("waitsFor").EnumerateArray().Single();
        Assert.That(wait.GetProperty("system").GetInt32(), Is.Zero);
        Assert.That(wait.GetProperty("reason").GetString(), Is.EqualTo("Conflict"));
        Assert.That(children[1].GetProperty("blocksParallelism").GetBoolean(), Is.False);
    }

    [Test]
    public async Task ServesTheNewestStateOnceItChanges()
    {
        _source.Latest = _game.RunFramesAndCapture();
        var first = await _client.GetStringAsync("/api/state");
        var again = await _client.GetStringAsync("/api/state");

        _game.World.Create(new Position());
        _source.Latest = _game.Session.Refresh();
        var changed = await _client.GetStringAsync("/api/state");

        Assert.That(again, Is.EqualTo(first));
        Assert.That(changed, Is.Not.EqualTo(first));
        Assert.That(JsonDocument.Parse(changed).RootElement.GetProperty("world").GetProperty("entities").GetInt32(), Is.EqualTo(302));
    }

    [Test]
    public async Task SendsAnETagWithTheState()
    {
        _source.Latest = _game.RunFramesAndCapture();

        var response = await _client.GetAsync("/api/state");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Headers.ETag, Is.Not.Null);
        Assert.That(response.Headers.CacheControl?.NoCache, Is.True, "no-cache lets the browser keep a copy and ask with the ETag, no-store would not");
        Assert.That(response.Headers.CacheControl?.NoStore, Is.False);
    }

    [Test]
    public async Task AnswersNotModifiedWithoutBodyIfTheClientHasTheState()
    {
        _source.Latest = _game.RunFramesAndCapture();
        var first = await _client.GetAsync("/api/state");

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        var second = await _client.SendAsync(request);

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.NotModified));
        Assert.That(await second.Content.ReadAsStringAsync(), Is.Empty);
        Assert.That(second.Headers.ETag, Is.EqualTo(first.Headers.ETag));
        Assert.That(second.Headers.CacheControl?.NoCache, Is.True);
    }

    [Test]
    public async Task AnswersTheNewStateWithAnotherETagOnceItChanged()
    {
        _source.Latest = _game.RunFramesAndCapture();
        var first = await _client.GetAsync("/api/state");

        _game.World.Create(new Position());
        _source.Latest = _game.Session.Refresh();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        var changed = await _client.SendAsync(request);

        Assert.That(changed.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(changed.Headers.ETag, Is.Not.EqualTo(first.Headers.ETag));
        Assert.That(await changed.Content.ReadAsStringAsync(), Is.Not.Empty);
    }

    [Test]
    public async Task AnswersTheFullStateToARequestWithoutETag()
    {
        _source.Latest = _game.RunFramesAndCapture();
        var first = await _client.GetAsync("/api/state");

        var second = await _client.GetAsync("/api/state");

        Assert.That(second.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(second.Headers.ETag, Is.EqualTo(first.Headers.ETag), "the state did not change, so the ETag did not either");
        Assert.That(await second.Content.ReadAsStringAsync(), Is.Not.Empty);
    }

    [Test]
    public async Task SendsNoETagBeforeTheFirstState()
    {
        var response = await _client.GetAsync("/api/state");

        Assert.That(response.Headers.ETag, Is.Null);
    }

    [Test]
    public async Task ServesThePerfettoTrace()
    {
        _source.Latest = _game.RunFramesAndCapture();

        var response = await _client.GetAsync("/api/trace.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

        Assert.That(response.Content.Headers.ContentDisposition?.FileName, Is.EqualTo("arch-trace.json"));
        Assert.That(document.RootElement.GetProperty("traceEvents").GetArrayLength(), Is.GreaterThan(0));
    }

    [Test]
    public async Task RefusesTheTraceBeforeTheFirstState()
    {
        var response = await _client.GetAsync("/api/trace.json");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.ServiceUnavailable));
    }

    [TestCase("/", "text/html")]
    [TestCase("/index.html", "text/html")]
    [TestCase("/app.js", "text/javascript")]
    [TestCase("/css/tokens.css", "text/css")]
    [TestCase("/css/views.css", "text/css")]
    [TestCase("/brand/arch-mark.png", "image/png")]
    [TestCase("/brand/arch-wordmark.png", "image/png")]
    [TestCase("/brand/favicon.png", "image/png")]
    [TestCase("/fonts/inter.woff2", "font/woff2")]
    [TestCase("/fonts/jetbrains-mono.woff2", "font/woff2")]
    [TestCase("/fonts/OFL-Inter.txt", "text/plain")]
    [TestCase("/views/world.js", "text/javascript")]
    [TestCase("/lib/dom.js", "text/javascript")]
    public async Task ServesTheDashboard(string path, string contentType)
    {
        var response = await _client.GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo(contentType));
        Assert.That(await response.Content.ReadAsStringAsync(), Is.Not.Empty);
    }

    [TestCase("/")]
    [TestCase("/app.js")]
    [TestCase("/css/tokens.css")]
    [TestCase("/api/state")]
    [TestCase("/metrics")]
    public async Task NeverLetsTheBrowserShowAnOldVersion(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.That(response.Headers.CacheControl?.NoCache, Is.True);
    }

    [Test]
    public async Task TheStartPageIsTheDashboard()
    {
        var html = await _client.GetStringAsync("/");

        Assert.That(html, Does.Contain("Arch").And.Contain("/app.js"));
    }

    [TestCase("/missing.js")]
    [TestCase("/views/missing.js")]
    [TestCase("/../Arch.Extended.Inspector.Web.dll")]
    [TestCase("/%2e%2e/Arch.Extended.Inspector.Web.dll")]
    public async Task AnswersNotFoundForEverythingElse(string path)
    {
        var response = await _client.GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task RejectsRequestsForOtherHostNames()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.Host = "evil.example.com";

        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [TestCase("localhost")]
    [TestCase("127.0.0.1")]
    [TestCase("LOCALHOST:5180")]
    public async Task AllowsTheLoopbackNames(string host)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        request.Headers.Host = host;

        var response = await _client.SendAsync(request);

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task AllowsAdditionalHostNamesIfAskedTo()
    {
        using var server = new InspectorServer(_source, new InspectorServerOptions { Url = "http://127.0.0.1:0", AllowedHosts = new[] { "my-machine" } });
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.Url) };

        using var allowed = new HttpRequestMessage(HttpMethod.Get, "/api/state");
        allowed.Headers.Host = "my-machine:5180";
        using var loopback = new HttpRequestMessage(HttpMethod.Get, "/api/state");

        Assert.That((await client.SendAsync(allowed)).StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await client.SendAsync(loopback)).StatusCode, Is.EqualTo(HttpStatusCode.Forbidden), "127.0.0.1 was not listed");
    }

    [Test]
    public void CanNotBeStartedTwice()
    {
        Assert.Throws<InvalidOperationException>(() => _server.Start());
    }

    [Test]
    public void CanBeDisposedTwice()
    {
        _server.Dispose();

        Assert.DoesNotThrow(() => _server.Dispose());
    }

    [Test]
    public async Task EveryModuleTheDashboardImportsIsEmbedded()
    {
        var pending = new Queue<string>(new[] { "/app.js" });
        var seen = new HashSet<string>();

        while (pending.Count > 0)
        {
            var path = pending.Dequeue();
            if (!seen.Add(path))
            {
                continue;
            }

            var response = await _client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{path} is imported but not embedded");

            foreach (Match match in Regex.Matches(await response.Content.ReadAsStringAsync(), @"from\s+'(?<target>\.{1,2}/[^']+)'"))
            {
                var directory = path.Substring(0, path.LastIndexOf('/') + 1);
                pending.Enqueue(new Uri(new Uri("http://x" + directory), match.Groups["target"].Value).AbsolutePath);
            }
        }

        Assert.That(seen, Is.SupersetOf(new[]
        {
            "/app.js", "/store.js", "/shell.js", "/views/overview.js", "/views/world.js", "/views/systems.js", "/views/timeline.js",
            "/views/findings.js", "/views/metrics.js", "/views/entities.js", "/lib/dom.js", "/lib/charts.js", "/lib/components.js", "/lib/icons.js",
            "/lib/entity-queries.js", "/lib/chart-math.js", "/lib/command-palette.js", "/lib/health.js", "/lib/theme.js"
        }));
    }

    [Test]
    public async Task EveryFileTheStartPageLinksToIsEmbedded()
    {
        var html = await _client.GetStringAsync("/");

        var links = Regex.Matches(html, @"(?:href|src)=""(?<target>/[^""]+)""").Select(match => match.Groups["target"].Value).ToArray();

        Assert.That(links, Does.Contain("/app.js").And.Contain("/css/tokens.css").And.Contain("/brand/favicon.png").And.Contain("/fonts/inter.woff2"));
        foreach (var link in links.Where(link => !link.StartsWith("#")))
        {
            Assert.That((await _client.GetAsync(link)).StatusCode, Is.EqualTo(HttpStatusCode.OK), $"{link} is linked but not embedded");
        }
    }
}
