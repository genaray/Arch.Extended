using Arch.Buffer;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.Tests;

[TestFixture]
internal sealed class CommandBufferSystemTests
{
    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    private sealed class DestroyingSystem : ISystem<float>
    {
        private readonly CommandBuffer _buffer;
        private readonly Entity _entity;

        public DestroyingSystem(CommandBuffer buffer, Entity entity)
        {
            _buffer = buffer;
            _entity = entity;
        }

        public void Initialize() { }
        public void BeforeUpdate(in float t) { }
        public void Update(in float t) => _buffer.Destroy(in _entity);
        public void AfterUpdate(in float t) { }
        public void Dispose() { }
    }

    [Test]
    public void Commands_AreAppliedWhereTheSystemSits()
    {
        var entity = _world.Create(new ComponentA());
        var playback = new CommandBufferSystem<float>(_world);
        var group = new Group<float>("Group", new DestroyingSystem(playback.Buffer, entity), playback);
        var delta = 1f;

        group.Update(in delta);

        Assert.That(_world.IsAlive(entity), Is.False);
    }

    [Test]
    public void Commands_AreNotAppliedBeforeThePlaybackSystemRuns()
    {
        var entity = _world.Create(new ComponentA());
        var playback = new CommandBufferSystem<float>(_world);
        var group = new Group<float>("Group", playback, new DestroyingSystem(playback.Buffer, entity));
        var delta = 1f;

        group.Update(in delta);
        Assert.That(_world.IsAlive(entity), Is.True);

        group.Update(in delta);
        Assert.That(_world.IsAlive(entity), Is.False);
    }

    [Test]
    public void Playback_HappensOnlyInTheChosenPhase()
    {
        var entity = _world.Create(new ComponentA());
        var playback = new CommandBufferSystem<float>(_world, SystemPhase.AfterUpdate);
        var delta = 1f;
        playback.Buffer.Destroy(in entity);

        playback.Update(in delta);
        Assert.That(_world.IsAlive(entity), Is.True);

        playback.AfterUpdate(in delta);
        Assert.That(_world.IsAlive(entity), Is.False);
    }

    [Test]
    public void ParallelGroup_RunsItAlone()
    {
        var first = new TestSystem("A").Writes<ComponentA>();
        var playback = new CommandBufferSystem<float>(_world);
        var group = new ParallelGroup<float>("Group", first, playback);

        var schedule = group.GetSchedule();

        Assert.That(schedule[1].RunsAlone, Is.True);
        Assert.That(schedule[1].WaitsFor, Is.EqualTo(new[] { new SystemWait<float>(first, WaitReason.Barrier) }));
    }

    [Test]
    public void ExternalBuffer_IsNotDisposedWithTheSystem()
    {
        using var buffer = new CommandBuffer();
        var system = new CommandBufferSystem<float>(_world, buffer);

        system.Dispose();

        Assert.That(() => buffer.Create(new ComponentType[] { Component<ComponentA>.ComponentType }), Throws.Nothing);
    }
}
