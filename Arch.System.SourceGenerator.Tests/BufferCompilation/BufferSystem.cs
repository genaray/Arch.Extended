using Arch.Buffer;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Tests query methods which receive the command buffer of their system.
/// </summary>
internal partial class BufferSystem : BaseTestSystem
{
    public BufferSystem(World world) : base(world) { }

    [Query]
    public void Destroy(in Entity entity, in IntComponentA a, CommandBuffer buffer)
    {
        if (a.Value > 0)
        {
            buffer.Destroy(in entity);
        }
    }

    // A static method has no system to take the buffer from, so it is passed in like any other data.
    [Query(AutoRun = false)]
    public static void Record(in Entity entity, in IntComponentB b, CommandBuffer buffer)
    {
        buffer.Destroy(in entity);
    }

    public override void Setup()
    {
        for (var index = 0; index < 3; index++)
        {
            World.Create(new IntComponentA { Value = 1 });
        }

        World.Create(new IntComponentA { Value = 0 });
        World.Create(new IntComponentB());
    }

    public override void Test()
    {
        base.Test();

        // The commands were applied right after the query, the buffer is empty again.
        Assert.That(World.CountEntities(new QueryDescription().WithAll<IntComponentA>()), Is.EqualTo(1));
        Assert.That(CommandBuffer.Size, Is.EqualTo(0));

        // Passed in explicitly, nothing plays it back for us.
        using var buffer = new CommandBuffer();
        RecordQuery(World, buffer);
        Assert.That(World.CountEntities(new QueryDescription().WithAll<IntComponentB>()), Is.EqualTo(1));
        buffer.Playback(World);
        Assert.That(World.CountEntities(new QueryDescription().WithAll<IntComponentB>()), Is.EqualTo(0));

        var access = new ComponentAccess();
        DescribeAccess(access);
        Assert.Multiple(() =>
        {
            Assert.That(access.IsExclusive, Is.False, "Recording into a buffer does not change the world.");
            Assert.That(access.Reads, Is.EquivalentTo(new[] { typeof(IntComponentA), typeof(IntComponentB) }));
        });
    }
}
