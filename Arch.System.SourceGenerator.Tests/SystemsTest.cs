using System;
using Arch.Core;
using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Runs tests for systems in each compilation.
///     Note that the compilation is shared across all tests, so the systems are not isolated.
///     As a result, the tests may not be completely independent. However, they are easier to debug.
///     Separately, the same tests are run in isolation in the Arch.System.SourceGenerator.Tests project.
/// </summary>
[TestFixture]
internal sealed class SystemsTest
{
    /// <summary>
    ///     Tests a system by creating it and running its update method.
    /// </summary>
    /// <typeparam name="T">
    ///     The type of the system to test, which must inherit from BaseSystem and must have a constructor that takes a World parameter.
    /// </typeparam>
    private static void TestSystem<T>() where T : BaseTestSystem
    {
        using var world = World.Create();
        var system = Activator.CreateInstance(typeof(T), world) as T;
        Assert.That(system, Is.Not.Null,
            $"System instance {typeof(T).Name} should not be null. Ensure it has a constructor that takes a single World param.");
        system.Setup();
        system.Test();
    }

    [Test]
    public void BasicCompilation()
    {
        TestSystem<BasicSystem>();
    }

    [Test]
    public void AttributeQueryCompilation()
    {
        TestSystem<AttributeQuerySystem>();
    }

    [Test]
    public void ParamQueryCompilation()
    {
        TestSystem<ParamQuerySystem>();
    }

    [Test]
    public void DataParamCompilation()
    {
        TestSystem<DataParamSystem>();
    }

    [Test]
    public void GeneratedUpdateCompilation()
    {
        TestSystem<GeneratedUpdateSystem>();
    }

    [Test]
    public void PhaseCompilation()
    {
        TestSystem<PhaseSystem>();
    }

    [Test]
    public void DerivedPhaseCompilation()
    {
        TestSystem<DerivedPhaseSystem>();
    }

    [Test]
    public void ManualUpdateCompilation()
    {
        TestSystem<ManualUpdateSystem>();
    }

    [Test]
    public void StructureCompilation()
    {
        TestSystem<StructureSystem>();
    }

    [Test]
    public void AccessCompilation()
    {
        TestSystem<AccessSystem>();
    }

    [Test]
    public void DerivedAccessCompilation()
    {
        TestSystem<DerivedAccessSystem>();
    }

    [Test]
    public void WorldAccessCompilation()
    {
        TestSystem<WorldAccessSystem>();
    }

    [Test]
    public void HandWrittenAccessCompilation()
    {
        TestSystem<HandWrittenAccessSystem>();
    }

    [Test]
    public void BufferCompilation()
    {
        TestSystem<BufferSystem>();
    }

    [Test]
    public void ParallelCompilation()
    {
        TestSystem<ParallelSystem>();
    }
}
