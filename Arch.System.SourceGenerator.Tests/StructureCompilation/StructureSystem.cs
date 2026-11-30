using System;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests.Other
{
    /// <summary>
    ///     Has the same short name as <see cref="Tests.IntComponentA"/> but lives somewhere else.
    /// </summary>
    internal struct IntComponentA
    {
        public int Value;
    }

    /// <summary>
    ///     Has the same name as <see cref="Arch.Core.Entity"/>, but is a component.
    /// </summary>
    internal struct Entity
    {
        public int Value;
    }
}

namespace Arch.System.SourceGenerator.Tests
{
    /// <summary>
    ///     A parameter attribute which only looks like the data attribute.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class DatabaseAttribute : Attribute { }

    /// <summary>
    ///     Tests that the generated code works with names that used to collide, nested and generic types and overloaded queries.
    /// </summary>
    internal partial class StructureSystem : BaseTestSystem
    {
        public StructureSystem(World world) : base(world) { }

        [Query]
        public void Collisions(ref IntComponentA chunk, ref Other.IntComponentA query, ref IntComponentB @event)
        {
            chunk.Value += 1;
            query.Value += 2;
            @event.Value += 3;
        }

        [Query]
        public void LookAlikes([Database] ref IntComponentC component, ref Other.Entity entity)
        {
            component.Value += 1;
            entity.Value += 1;
        }

        [Query]
        public void Touch(ref IntComponentD component)
        {
            component.Value += 1;
        }

        [Query]
        public void Touch([Data] int amount, ref IntComponentD component)
        {
            component.Value += amount;
        }

        internal partial class NestedSystem : BaseSystem<World, int>
        {
            public NestedSystem(World world) : base(world) { }

            [Query]
            public void Nested(ref IntComponentA component)
            {
                component.Value += 10;
            }
        }

        public override void Setup()
        {
            World.Create(new IntComponentA(), new Other.IntComponentA(), new IntComponentB());
            World.Create(new IntComponentC(), new Other.Entity());
            World.Create(new IntComponentD());
        }

        public override void Test()
        {
            base.Test();
            Assert.Multiple(() =>
            {
                Assert.That(Sum<IntComponentA>(), Is.EqualTo(1));
                Assert.That(Sum<Other.IntComponentA>(), Is.EqualTo(2));
                Assert.That(Sum<IntComponentB>(), Is.EqualTo(3));
                Assert.That(Sum<IntComponentC>(), Is.EqualTo(1));
                Assert.That(Sum<Other.Entity>(), Is.EqualTo(1));

                // Both overloads ran, the second one with the data passed to Update.
                Assert.That(Sum<IntComponentD>(), Is.EqualTo(1));
            });

            var nested = new NestedSystem(World);
            nested.Update(0);
            Assert.That(Sum<IntComponentA>(), Is.EqualTo(11));

            var generic = new GenericHolder<int>.InnerSystem(World);
            generic.Update(0);
            Assert.That(Sum<IntComponentA>(), Is.EqualTo(111));
        }

        private int Sum<T>()
        {
            var total = 0;
            var query = new QueryDescription().WithAll<T>();
            World.Query(in query, (Entity entity) =>
            {
                total += ValueOf(World.Get<T>(entity));
            });
            return total;
        }

        private static int ValueOf<T>(T component)
        {
            return component switch
            {
                IntComponentA a => a.Value,
                Other.IntComponentA a => a.Value,
                IntComponentB b => b.Value,
                IntComponentC c => c.Value,
                IntComponentD d => d.Value,
                Other.Entity e => e.Value,
                _ => throw new InvalidOperationException()
            };
        }
    }

    /// <summary>
    ///     A generic type with constraints around a system.
    /// </summary>
    internal partial class GenericHolder<T> where T : struct
    {
        internal partial class InnerSystem : BaseSystem<World, int>
        {
            public InnerSystem(World world) : base(world) { }

            [Query]
            public void Inner(ref IntComponentA component)
            {
                component.Value += 100;
            }
        }
    }
}
