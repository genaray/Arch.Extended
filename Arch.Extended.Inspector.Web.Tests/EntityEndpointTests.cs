using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Arch.Core;
using Arch.Extended.Inspector.Systems;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Web.Tests;

[TestFixture]
internal sealed class EntityEndpointTests
{
    private static readonly string PositionName = typeof(Position).FullName!;
    private static readonly string VelocityName = typeof(Velocity).FullName!;
    private static readonly string NamedName = typeof(Named).FullName!;

    private TestWorld _game = null!;
    private InspectorServer _server = null!;
    private HttpClient _client = null!;
    private IDisposable _ticking = null!;

    [SetUp]
    public void SetUp()
    {
        _game = new TestWorld();
        _game.RunFramesAndCapture();
        _server = new InspectorServer(_game.Session, new InspectorServerOptions { Url = "http://127.0.0.1:0" });
        _server.Start();
        _client = new HttpClient { BaseAddress = new Uri(_server.Url) };
        _ticking = _game.StartTicking();
    }

    [TearDown]
    public void TearDown()
    {
        _ticking.Dispose();
        _client.Dispose();
        _server.Dispose();
        _game.Dispose();
    }

    private async Task<JsonElement> GetJson(string url)
    {
        var response = await _client.GetAsync(url);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    [Test]
    public async Task ListsTheEntitiesOfTheGame()
    {
        var page = await GetJson("/api/entities");

        Assert.That(page.GetProperty("total").GetInt32(), Is.EqualTo(301));
        Assert.That(page.GetProperty("archetypeCount").GetInt32(), Is.EqualTo(2));
        Assert.That(page.GetProperty("items").GetArrayLength(), Is.EqualTo(100));
        var first = page.GetProperty("items")[0];
        Assert.That(first.GetProperty("archetype").GetString(), Is.EqualTo("Position + Velocity"));
        Assert.That(first.TryGetProperty("id", out _), Is.True);
        Assert.That(first.TryGetProperty("version", out _), Is.True);
    }

    [Test]
    public async Task FiltersWithTheQueryString()
    {
        var withNamed = await GetJson($"/api/entities?with={Uri.EscapeDataString(NamedName)}");
        var withoutVelocity = await GetJson($"/api/entities?with={Uri.EscapeDataString(PositionName)}&without={Uri.EscapeDataString(VelocityName)}");
        var both = await GetJson($"/api/entities?with={Uri.EscapeDataString(PositionName)}&with={Uri.EscapeDataString(VelocityName)}");
        var any = await GetJson($"/api/entities?any={Uri.EscapeDataString(NamedName)}&any={Uri.EscapeDataString(VelocityName)}");

        Assert.That(withNamed.GetProperty("total").GetInt32(), Is.EqualTo(1));
        Assert.That(withoutVelocity.GetProperty("total").GetInt32(), Is.EqualTo(1));
        Assert.That(both.GetProperty("total").GetInt32(), Is.EqualTo(300));
        Assert.That(any.GetProperty("total").GetInt32(), Is.EqualTo(301));
    }

    [Test]
    public async Task FiltersByValuesWithWhere()
    {
        var empty = await GetJson($"/api/entities?where={Uri.EscapeDataString($"{NamedName}|Name|==|")}");
        var none = await GetJson($"/api/entities?where={Uri.EscapeDataString($"{NamedName}|Name|contains|a|b")}");

        Assert.That(empty.GetProperty("total").GetInt32(), Is.EqualTo(1));
        Assert.That(empty.GetProperty("truncated").GetBoolean(), Is.False);
        Assert.That(none.GetProperty("total").GetInt32(), Is.Zero, "the value is everything after the third bar");
    }

    [Test]
    public async Task AnswersBadRequestWithTheReasonForAFilterThatMakesNoSense()
    {
        var response = await _client.GetAsync($"/api/entities?where={Uri.EscapeDataString($"{NamedName}|Nope|==|1")}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString(), Does.Contain("no field 'Nope'"));
    }

    [Test]
    public async Task ListsTheFieldsOfAComponent()
    {
        var fields = await GetJson($"/api/fields?component={Uri.EscapeDataString(NamedName)}");
        var missing = await _client.GetAsync("/api/fields?component=Nope");

        Assert.That(fields[0].GetProperty("path").GetString(), Is.EqualTo("Name"));
        Assert.That(fields[0].GetProperty("kind").GetString(), Is.EqualTo("Text"));
        Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task SaysWhereAnEntityIsStored()
    {
        var item = (await GetJson($"/api/entities?with={Uri.EscapeDataString(NamedName)}")).GetProperty("items")[0];
        var details = await GetJson($"/api/entities/{item.GetProperty("id").GetInt32()}/{item.GetProperty("version").GetInt32()}");

        var storage = details.GetProperty("storage");
        Assert.That(storage.GetProperty("archetypeEntities").GetInt32(), Is.EqualTo(1));
        Assert.That(storage.GetProperty("chunkCapacity").GetInt32(), Is.GreaterThan(0));
        Assert.That(item.GetProperty("chunk").GetInt32(), Is.EqualTo(storage.GetProperty("chunk").GetInt32()));
    }

    [Test]
    public async Task PagesWithSkipAndTake()
    {
        var all = await GetJson("/api/entities?take=500");
        var page = await GetJson("/api/entities?skip=10&take=5");

        Assert.That(page.GetProperty("skip").GetInt32(), Is.EqualTo(10));
        Assert.That(page.GetProperty("items").GetArrayLength(), Is.EqualTo(5));
        Assert.That(page.GetProperty("items")[0].GetProperty("id").GetInt32(), Is.EqualTo(all.GetProperty("items")[10].GetProperty("id").GetInt32()));
    }

    [Test]
    public async Task IgnoresNonsenseInTheQueryString()
    {
        var page = await GetJson("/api/entities?skip=abc&take=-&with=");

        Assert.That(page.GetProperty("total").GetInt32(), Is.EqualTo(301));
    }

    [Test]
    public async Task InspectsAnEntity()
    {
        var item = (await GetJson($"/api/entities?with={Uri.EscapeDataString(NamedName)}")).GetProperty("items")[0];

        var details = await GetJson($"/api/entities/{item.GetProperty("id").GetInt32()}/{item.GetProperty("version").GetInt32()}");

        Assert.That(details.GetProperty("archetype").GetString(), Is.EqualTo("Position + Named"));
        Assert.That(details.GetProperty("worldId").GetInt32(), Is.EqualTo(_game.World.Id));
        var named = details.GetProperty("components").EnumerateArray().Single(component => component.GetProperty("name").GetString() == nameof(Named));
        Assert.That(named.GetProperty("fullName").GetString(), Is.EqualTo(NamedName));
        Assert.That(named.GetProperty("byteSize").GetInt32(), Is.GreaterThan(0));
        var value = named.GetProperty("value");
        Assert.That(value.GetProperty("kind").GetString(), Is.EqualTo("Struct"));
        Assert.That(value.GetProperty("children")[0].GetProperty("name").GetString(), Is.EqualTo("Name"));
    }

    [Test]
    public async Task AnswersNotFoundForAnEntityThatIsGone()
    {
        var response = await _client.GetAsync("/api/entities/987654/1");
        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(body.GetProperty("error").GetString(), Does.Contain("does not exist"));
    }

    [Test]
    public async Task AnswersNotFoundIfTheIdWasReusedByAnotherEntity()
    {
        var item = (await GetJson($"/api/entities?with={Uri.EscapeDataString(NamedName)}")).GetProperty("items")[0];
        var id = item.GetProperty("id").GetInt32();
        var version = item.GetProperty("version").GetInt32();

        var response = await _client.GetAsync($"/api/entities/{id}/{version + 1}");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [Test]
    public async Task SaysSoIfTheGameDoesNotAnswer()
    {
        _ticking.Dispose();
        using var impatient = new TestWorld();
        impatient.Session.Dispose();
        using var session = new InspectorSession<float>(impatient.World, new[] { impatient.Update }, new InspectorSessionOptions { PublishMetrics = false, EntityRequestTimeout = TimeSpan.FromMilliseconds(100) });
        using var server = new InspectorServer(session, new InspectorServerOptions { Url = "http://127.0.0.1:0" });
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.Url) };

        var response = await client.GetAsync("/api/entities");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.GatewayTimeout));
        Assert.That(await response.Content.ReadAsStringAsync(), Does.Contain("Is it still running"));
        _ticking = _game.StartTicking();
    }

    [Test]
    public async Task SaysSoIfThereIsNoEntitySource()
    {
        using var server = new InspectorServer(new FixedSource(), new InspectorServerOptions { Url = "http://127.0.0.1:0" });
        server.Start();
        using var client = new HttpClient { BaseAddress = new Uri(server.Url) };

        Assert.That((await client.GetAsync("/api/entities")).StatusCode, Is.EqualTo(HttpStatusCode.NotImplemented));
        Assert.That((await client.GetAsync("/api/entities/1/1")).StatusCode, Is.EqualTo(HttpStatusCode.NotImplemented));
    }

    [Test]
    public async Task ServesTheHistoryOfTheGame()
    {
        _game.RunFramesAndCapture(5);
        _game.Session.Refresh();

        var state = await GetJson("/api/state");
        var history = state.GetProperty("history");
        var count = history.GetProperty("times").GetArrayLength();

        Assert.That(count, Is.GreaterThanOrEqualTo(2));
        foreach (var series in new[] { "entities", "allocatedBytes", "changesPerSecond", "systemMs", "parallelism" })
        {
            Assert.That(history.GetProperty(series).GetArrayLength(), Is.EqualTo(count), series);
        }

        var systems = history.GetProperty("systems").EnumerateArray().ToDictionary(item => item.GetProperty("name").GetString()!);
        Assert.That(systems.Keys, Does.Contain(nameof(MoveSystem)));
        Assert.That(systems[nameof(MoveSystem)].GetProperty("values").GetArrayLength(), Is.EqualTo(count));
        Assert.That(history.GetProperty("times").EnumerateArray().Select(time => time.GetInt64()), Is.Ordered);
    }
}
