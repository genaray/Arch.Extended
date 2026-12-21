using NUnit.Framework;

namespace Arch.System.Tests;

[TestFixture]
internal sealed class GroupTests
{
    private const float Delta = 0.5f;

    private List<string> _log = null!;

    [SetUp]
    public void SetUp()
    {
        _log = new List<string>();
    }

    private TestSystem Create(string name) => new(name, _log);

    [Test]
    public void RunsPhasesOfAllSystemsInOrderOfAddition()
    {
        var group = new Group<float>("Group", Create("A"), Create("B"));
        var delta = Delta;

        group.Initialize();
        group.BeforeUpdate(in delta);
        group.Update(in delta);
        group.AfterUpdate(in delta);
        group.Dispose();

        Assert.That(_log, Is.EqualTo(new[]
        {
            "A.Initialize", "B.Initialize",
            "A.BeforeUpdate", "B.BeforeUpdate",
            "A.Update", "B.Update",
            "A.AfterUpdate", "B.AfterUpdate",
            "A.Dispose", "B.Dispose"
        }));
    }

    [Test]
    public void PassesDataToSystems()
    {
        var system = Create("A");
        var group = new Group<float>("Group", system);
        var delta = Delta;

        group.Update(in delta);

        Assert.That(system.LastData, Is.EqualTo(Delta));
    }

    [Test]
    public void Get_FindsSystemInNestedGroupEvenIfEarlierNestedGroupHasNone()
    {
        var wanted = Create("Wanted");
        var root = new Group<float>("Root",
            new Group<float>("Empty", Array.Empty<ISystem<float>>()),
            new Group<float>("Other", Create("Other")),
            new Group<float>("Target", wanted));

        Assert.That(root.Get<TestSystem>(), Is.Not.Null);
        Assert.That(root.Get<Group<float>>(), Is.Not.Null);
        Assert.That(root.Get<TestSystem>()!.Name, Is.EqualTo("Other"));
        Assert.That(root.Find<TestSystem>(), Does.Contain(wanted));
    }

    [Test]
    public void Get_ReturnsDefaultIfNothingMatches()
    {
        var group = new Group<float>("Group", (ISystem<float>)new Group<float>("Nested", Create("A")));

        Assert.That(group.Get<OtherSystem>(), Is.Null);
    }

    [Test]
    public void Find_ReturnsAllSystemsOfAllNestedGroupsInOrder()
    {
        var group = new Group<float>("Group", Create("A"), new Group<float>("Nested", Create("B"), Create("C")), Create("D"));

        var names = group.Find<TestSystem>().Select(system => system.Name);

        Assert.That(names, Is.EqualTo(new[] { "A", "B", "C", "D" }));
    }

    [Test]
    public void Find_WithListAppendsResults()
    {
        var group = new Group<float>("Group", Create("A"), Create("B"));
        var results = new List<TestSystem>();

        group.Find(results);

        Assert.That(results, Has.Count.EqualTo(2));
    }

    [Test]
    public void Add_AfterInitialize_InitializesSystemImmediately()
    {
        var group = new Group<float>("Group", Create("A"));
        group.Initialize();
        _log.Clear();

        group.Add(Create("Late"));

        Assert.That(_log, Is.EqualTo(new[] { "Late.Initialize" }));
    }

    [Test]
    public void Add_BeforeInitialize_DoesNotInitializeSystem()
    {
        var group = new Group<float>("Group");

        group.Add(Create("A"));

        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void Remove_RemovesSystemWithoutDisposingIt()
    {
        var system = Create("A");
        var group = new Group<float>("Group", system, Create("B"));

        var removed = group.Remove(system);

        Assert.That(removed, Is.True);
        Assert.That(group.Count, Is.EqualTo(1));
        Assert.That(_log, Is.Empty);
        Assert.That(group.Remove(system), Is.False);
    }

    [Test]
    public void Dispose_CallsNestedGroupOverride()
    {
        var root = new Group<float>("Root");
        root.Add(new ResourceGroup(Create("Shared"), Create("Child")));

        root.Dispose();

        Assert.That(_log, Is.EqualTo(new[] { "Child.Dispose", "Shared.Dispose" }));
    }

    [Test]
    public void Dispose_DisposesEverySystemEvenIfOneThrows()
    {
        var failing = Create("Failing");
        failing.ThrowOnDispose = new InvalidOperationException("boom");
        var group = new Group<float>("Group", failing, Create("After"));

        var exception = Assert.Throws<AggregateException>(() => group.Dispose());

        Assert.That(exception!.InnerExceptions, Has.Count.EqualTo(1));
        Assert.That(_log, Is.EqualTo(new[] { "Failing.Dispose", "After.Dispose" }));
    }

    [Test]
    public void DisabledSystem_IsSkippedButStillInitializedAndDisposed()
    {
        var system = Create("A");
        system.Enabled = false;
        var group = new Group<float>("Group", system);
        var delta = Delta;

        group.Initialize();
        group.BeforeUpdate(in delta);
        group.Update(in delta);
        group.AfterUpdate(in delta);
        group.Dispose();

        Assert.That(_log, Is.EqualTo(new[] { "A.Initialize", "A.Dispose" }));
    }

    [Test]
    public void DisabledGroup_SkipsAllSystems()
    {
        var group = new Group<float>("Group", Create("A")) { Enabled = false };
        var delta = Delta;

        group.Update(in delta);

        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void Observer_ReceivesEverySystemAndPhase()
    {
        var group = new Group<float>("Group", Create("A"), Create("B"));
        var observer = new RecordingObserver();
        group.Observer = observer;
        var delta = Delta;

        group.BeforeUpdate(in delta);
        group.Update(in delta);
        group.AfterUpdate(in delta);

        Assert.That(observer.Entries, Is.EqualTo(new[]
        {
            "A:BeforeUpdate", "B:BeforeUpdate",
            "A:Update", "B:Update",
            "A:AfterUpdate", "B:AfterUpdate"
        }));
    }

    [Test]
    public void Observer_IsToldBeforeEachSystemRuns()
    {
        var group = new Group<float>("Group", Create("A"), Create("B"));
        var observer = new OrderObserver();
        group.Observer = observer;
        var delta = Delta;

        group.Update(in delta);

        Assert.That(observer.Entries, Is.EqualTo(new[] { "before A", "after A", "before B", "after B" }));
    }

    [Test]
    public void Observer_WithoutTheHookStillWorks()
    {
        var group = new Group<float>("Group", Create("A")) { Observer = new RecordingObserver() };
        var delta = Delta;

        Assert.DoesNotThrow(() => group.Update(in delta));
    }

    [Test]
    public void Observer_IsNotCalledForDisabledSystems()
    {
        var system = Create("A");
        system.Enabled = false;
        var group = new Group<float>("Group", system) { Observer = new RecordingObserver() };
        var delta = Delta;

        group.Update(in delta);

        Assert.That(((RecordingObserver)group.Observer!).Entries, Is.Empty);
    }

    [Test]
    public void Enumeration_ReturnsSystemsInOrder()
    {
        var a = Create("A");
        var b = Create("B");
        var group = new Group<float>("Group", a, b);

        Assert.That(group, Is.EqualTo(new[] { a, b }));
    }

    [Test]
    public void ToString_ListsNameAndSystems()
    {
        var group = new Group<float>("Group", Create("A"), Create("B"));

        Assert.That(group.ToString(), Is.EqualTo("Group = { Name = Group, Systems = { TestSystem,TestSystem } } "));
    }

    private sealed class ResourceGroup(IDisposable resource, ISystem<float> child) : Group<float>("Nested", child)
    {
        public override void Dispose()
        {
            try
            {
                base.Dispose();
            }
            finally
            {
                resource.Dispose();
            }
        }
    }

    private sealed class OtherSystem : BaseSystem<object, float>
    {
        public OtherSystem() : base(new object()) { }
    }

    private sealed class RecordingObserver : ISystemObserver<float>
    {
        public List<string> Entries { get; } = new();

        public void OnSystemExecuted(ISystem<float> system, SystemPhase phase, TimeSpan elapsed)
        {
            Assert.That(elapsed, Is.GreaterThanOrEqualTo(TimeSpan.Zero));
            Entries.Add($"{((TestSystem)system).Name}:{phase}");
        }
    }

    private sealed class OrderObserver : ISystemObserver<float>
    {
        public List<string> Entries { get; } = new();

        public void OnSystemExecuting(ISystem<float> system, SystemPhase phase)
        {
            Entries.Add($"before {((TestSystem)system).Name}");
        }

        public void OnSystemExecuted(ISystem<float> system, SystemPhase phase, TimeSpan elapsed)
        {
            Entries.Add($"after {((TestSystem)system).Name}");
        }
    }
}
