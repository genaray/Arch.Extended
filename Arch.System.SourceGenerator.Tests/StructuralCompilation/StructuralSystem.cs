using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests
{
    /// <summary>
    ///     Tests that structural queries, query methods marked with <c>[StructuralChange]</c>, may move and destroy the entities they visit
    ///     and that what they write to a component after moving the entity is not lost.
    /// </summary>
    internal partial class StructuralSystem : BaseTestSystem
    {
        // More than fit into one small chunk, so the changes cross chunk borders.
        private const int Amount = 5000;

        public StructuralSystem(World world) : base(world) { }

        [Query, StructuralChange]
        public void Promote(in Entity entity, ref IntComponentA component)
        {
            component.Value += 1;
            World.Add(entity, new IntComponentB { Value = 1 });

            // The entity that was passed in is still the entity after it moved, it is a copy and not a reference to the row it left.
            Assert.That(World.Has<IntComponentB>(entity), Is.True);
            component.Value += 10;
        }

        [Query(AutoRun = false), StructuralChange]
        public void Cleanup([Data] int limit, in Entity entity, in IntComponentC component)
        {
            if (component.Value >= limit)
            {
                World.Destroy(entity);
            }
        }

        public override void Setup()
        {
            for (var index = 0; index < Amount; index++)
            {
                World.Create(new IntComponentA());
                World.Create(new IntComponentC { Value = index });
            }
        }

        public override void Test()
        {
            // Update runs Promote only, Cleanup is called by hand.
            base.Test();

            var withB = 0;
            var promoted = new QueryDescription().WithAll<IntComponentA, IntComponentB>();
            World.Query(in promoted, (ref IntComponentA a, ref IntComponentB b) =>
            {
                withB++;
                Assert.That(a.Value, Is.EqualTo(11), "The value written after the entity moved has to reach it.");
            });
            Assert.That(withB, Is.EqualTo(Amount));

            CleanupQuery(World, Amount / 2);
            Assert.That(World.CountEntities(new QueryDescription().WithAll<IntComponentC>()), Is.EqualTo(Amount / 2));
            Assert.That(World.Size, Is.EqualTo(Amount + Amount / 2));
        }
    }
}
