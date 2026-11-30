using Arch.Core;
using Arch.Extended.Inspector.Systems;
using Arch.System;

namespace Arch.Extended.Inspector.Web.Tests;

public struct Position
{
    public float X, Y;
}

public struct Velocity
{
    public float X, Y;
}

public struct Named
{
    public string Name;
}

public sealed class MoveSystem : BaseSystem<World, float>
{
    public MoveSystem(World world)
        : base(world)
    {
    }

    public override void Update(in float t)
    {
        Thread.Sleep(1);
    }

    public override void DescribeAccess(ComponentAccess access)
    {
        access.Write<Position>().Read<Velocity>();
    }
}

public sealed class LegacySystem : BaseSystem<World, float>
{
    public LegacySystem(World world)
        : base(world)
    {
    }
}

/// <summary>
///     A world with two groups of systems, run for a few frames and captured by a session.
/// </summary>
internal sealed class TestWorld : IDisposable
{
    public TestWorld(bool publishMetrics = false)
    {
        World = World.Create();
        for (var index = 0; index < 300; index++)
        {
            World.Create(new Position(), new Velocity());
        }

        World.Create(new Position(), new Named());

        Update = new Group<float>("Update", new ISystem<float>[] { new MoveSystem(World), new LegacySystem(World) });
        Session = new InspectorSession<float>(World, new[] { Update }, new InspectorSessionOptions { PublishMetrics = publishMetrics });
    }

    public World World { get; }

    public Group<float> Update { get; }

    public InspectorSession<float> Session { get; }

    public InspectorState RunFramesAndCapture(int frames = 5)
    {
        var delta = 0.016f;
        for (var frame = 0; frame < frames; frame++)
        {
            Update.BeforeUpdate(in delta);
            Update.Update(in delta);
            Update.AfterUpdate(in delta);
        }

        return Session.Refresh();
    }

    /// <summary>
    ///     Runs frames the way a game does: update the systems, then tick the session, so that every frame is recorded.
    /// </summary>
    public InspectorState RunTickedFramesAndCapture(int frames)
    {
        var delta = 0.016f;
        Session.Tick();
        for (var frame = 0; frame < frames; frame++)
        {
            Update.BeforeUpdate(in delta);
            Update.Update(in delta);
            Update.AfterUpdate(in delta);
            Session.Tick();
        }

        return Session.Refresh();
    }

    /// <summary>
    ///     Plays the part of the game thread: ticks the session until the returned object is disposed.
    /// </summary>
    public IDisposable StartTicking()
    {
        var stop = new CancellationTokenSource();
        var loop = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Session.Tick();
                Thread.Sleep(2);
            }
        });

        return new Ticking(stop, loop);
    }

    public void Dispose()
    {
        Session.Dispose();
        World.Dispose();
    }

    private sealed class Ticking : IDisposable
    {
        private readonly CancellationTokenSource _stop;
        private readonly Task _loop;

        public Ticking(CancellationTokenSource stop, Task loop)
        {
            _stop = stop;
            _loop = loop;
        }

        public void Dispose()
        {
            _stop.Cancel();
            _loop.Wait();
            _stop.Dispose();
        }
    }
}

/// <summary>
///     A source whose state the test decides.
/// </summary>
internal sealed class FixedSource : Arch.Extended.Inspector.Systems.IInspectorStateSource
{
    public InspectorState? Latest { get; set; }
}
