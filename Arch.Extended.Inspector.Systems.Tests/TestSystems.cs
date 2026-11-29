using Arch.Core;
using Arch.System;

namespace Arch.Extended.Inspector.Systems.Tests;

public struct Position
{
    public float X, Y;
}

public struct Velocity
{
    public float X, Y;
}

public struct Health
{
    public int Points;
}

/// <summary>
///     A system that takes a fixed time and declares what it touches.
/// </summary>
public sealed class DeclaredSystem : BaseSystem<World, float>
{
    private readonly TimeSpan _duration;

    public DeclaredSystem(World world, TimeSpan duration = default)
        : base(world)
    {
        _duration = duration;
    }

    public override void Update(in float t)
    {
        if (_duration > TimeSpan.Zero)
        {
            Thread.Sleep(_duration);
        }
    }

    public override void DescribeAccess(ComponentAccess access)
    {
        access.Read<Position>().Write<Velocity>();
    }
}

public sealed class OtherDeclaredSystem : BaseSystem<World, float>
{
    private readonly TimeSpan _duration;

    public OtherDeclaredSystem(World world, TimeSpan duration = default)
        : base(world)
    {
        _duration = duration;
    }

    public override void Update(in float t)
    {
        if (_duration > TimeSpan.Zero)
        {
            Thread.Sleep(_duration);
        }
    }

    public override void DescribeAccess(ComponentAccess access)
    {
        access.Write<Health>();
    }
}

/// <summary>
///     A system that does not say what it touches.
/// </summary>
public sealed class UndeclaredSystem : BaseSystem<World, float>
{
    public UndeclaredSystem(World world)
        : base(world)
    {
    }
}

public sealed class RecordingObserver : ISystemObserver<float>
{
    public List<string> Reports { get; } = new();

    public void OnSystemExecuted(ISystem<float> system, SystemPhase phase, TimeSpan elapsed)
    {
        Reports.Add($"{system.GetType().Name}.{phase}");
    }
}
