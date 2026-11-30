using Arch.Core;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Cache;
using Arch.System;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Systems.Tests;

[TestFixture]
internal sealed class SystemInsightsTests
{
    private World _world = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
        for (var index = 0; index < 1000; index++)
        {
            _world.Create(new Position(), new Velocity());
        }

        for (var index = 0; index < 500; index++)
        {
            _world.Create(new Position());
        }
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void RelatesTheDurationToTheEntitiesAndBytesOfTheDeclaredComponents()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new DeclaredSystem(_world)));
        var timings = new[] { Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1)) };

        var insight = SystemInsights.Compute(tree, timings, WorldSnapshotter.Capture(_world)).Single();

        Assert.That(insight.Name, Is.EqualTo(nameof(DeclaredSystem)));
        Assert.That(insight.Entities, Is.EqualTo(1000));
        Assert.That(insight.BytesTouched, Is.EqualTo(1000 * 16));
        Assert.That(insight.WorkingSet, Is.EqualTo(CacheLevel.L1));
        Assert.That(insight.NanosecondsPerEntity, Is.EqualTo(1000).Within(0.001));
        Assert.That(insight.GigabytesPerSecond, Is.EqualTo(0.016).Within(0.0001));
    }

    [Test]
    public void SkipsWhatCanNotBeRelated()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new UndeclaredSystem(_world), new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));
        var timings = new[]
        {
            Timing(nameof(UndeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1)),
            Timing("Root", SystemPhase.Update, TimeSpan.FromMilliseconds(1)),
            Timing(nameof(DeclaredSystem), SystemPhase.BeforeUpdate, TimeSpan.FromMilliseconds(1)),
            Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1))
        };

        var insights = SystemInsights.Compute(tree, timings, WorldSnapshotter.Capture(_world));

        Assert.That(insights, Is.Empty, "exclusive systems, groups, other phases and systems without matching entities have no insight");
    }

    [Test]
    public void OrdersTheSlowestPerEntityFirst()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));
        _world.Create(new Health());
        var timings = new[]
        {
            Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1)),
            Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1))
        };

        var insights = SystemInsights.Compute(tree, timings, WorldSnapshotter.Capture(_world));

        Assert.That(insights.Select(insight => insight.Name), Is.EqualTo(new[] { nameof(OtherDeclaredSystem), nameof(DeclaredSystem) }));
    }

    internal static SystemTiming Timing(string name, SystemPhase phase, TimeSpan mean, long count = 100)
    {
        return new SystemTiming(name, typeof(object), phase, count, TimeSpan.FromTicks(mean.Ticks * count), mean, mean, mean, mean, mean, mean, mean);
    }
}

[TestFixture]
internal sealed class SystemAdvisorTests
{
    private World _world = null!;
    private SystemAdvisorOptions _options = null!;

    [SetUp]
    public void SetUp()
    {
        _world = World.Create();
        _options = new SystemAdvisorOptions();
    }

    [TearDown]
    public void TearDown()
    {
        _world.Dispose();
    }

    [Test]
    public void ExclusiveRuleReportsUndeclaredSystemsInParallelGroups()
    {
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new UndeclaredSystem(_world));
        var tree = SystemTree.Describe(parallel);

        var finding = new ExclusiveSystemRule().Evaluate(new SystemAdvisorContext(tree, Array.Empty<SystemTiming>())).Single();

        Assert.That(finding.Subject, Is.EqualTo(nameof(UndeclaredSystem)));
        Assert.That(finding.Suggestion, Does.Contain("DescribeAccess"));
    }

    [Test]
    public void ExclusiveRuleExplainsNestedGroups()
    {
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new Group<float>("Nested", new DeclaredSystem(_world)));
        var tree = SystemTree.Describe(parallel);

        var finding = new ExclusiveSystemRule().Evaluate(new SystemAdvisorContext(tree, Array.Empty<SystemTiming>())).Single();

        Assert.That(finding.Subject, Is.EqualTo("Nested"));
        Assert.That(finding.Suggestion, Does.StartWith("Groups always run alone"));
    }

    [Test]
    public void ExclusiveRuleIsQuietIfEverythingDeclaresItsAccess()
    {
        var tree = SystemTree.Describe(new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));

        Assert.That(new ExclusiveSystemRule().Evaluate(new SystemAdvisorContext(tree, Array.Empty<SystemTiming>())), Is.Empty);
    }

    [Test]
    public void DominantRuleReportsTheSystemThatTakesMostOfTheTime()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));
        var timings = new[]
        {
            SystemInsightsTests.Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(9)),
            SystemInsightsTests.Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1))
        };

        var finding = new DominantSystemRule(_options).Evaluate(new SystemAdvisorContext(tree, timings)).Single();

        Assert.That(finding.Subject, Is.EqualTo(nameof(DeclaredSystem)));
        Assert.That(finding.Message, Does.Contain("90%"));
    }

    [Test]
    public void DominantRuleIgnoresGroupsBalancedSystemsAndTooFewSamples()
    {
        var tree = SystemTree.Describe(new Group<float>("Root", new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));
        var rule = new DominantSystemRule(_options);

        var balanced = new[]
        {
            SystemInsightsTests.Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(5)),
            SystemInsightsTests.Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(4))
        };
        var groupHeavy = new[]
        {
            SystemInsightsTests.Timing("Root", SystemPhase.Update, TimeSpan.FromMilliseconds(100)),
            SystemInsightsTests.Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(5)),
            SystemInsightsTests.Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(4))
        };
        var fewSamples = new[]
        {
            SystemInsightsTests.Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(9), count: 3),
            SystemInsightsTests.Timing(nameof(OtherDeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(1), count: 3)
        };
        var single = new[] { SystemInsightsTests.Timing(nameof(DeclaredSystem), SystemPhase.Update, TimeSpan.FromMilliseconds(9)) };

        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, balanced)), Is.Empty);
        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, groupHeavy)), Is.Empty);
        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, fewSamples)), Is.Empty);
        Assert.That(rule.Evaluate(new SystemAdvisorContext(tree, single)), Is.Empty);
    }

    [TestCase(1, 10, true)]
    [TestCase(1, 4, false)]
    [TestCase(0.01, 0.1, false)]
    public void UnstableRuleReportsSlowOutliers(double medianMilliseconds, double p99Milliseconds, bool expected)
    {
        var timing = new SystemTiming(
            "Spiky",
            typeof(object),
            SystemPhase.Update,
            100,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromMilliseconds(medianMilliseconds),
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(p99Milliseconds),
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(medianMilliseconds),
            TimeSpan.FromMilliseconds(p99Milliseconds),
            TimeSpan.FromMilliseconds(p99Milliseconds));
        var tree = SystemTree.Describe(new Group<float>("Root"));

        var findings = new UnstableSystemRule(_options).Evaluate(new SystemAdvisorContext(tree, new[] { timing })).ToArray();

        Assert.That(findings.Length, Is.EqualTo(expected ? 1 : 0));
        if (expected)
        {
            Assert.That(findings[0].Severity, Is.EqualTo(FindingSeverity.Warning));
            Assert.That(findings[0].Subject, Is.EqualTo("Spiky"));
        }
    }

    [Test]
    public void AdvisorOrdersWarningsFirst()
    {
        var parallel = new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new UndeclaredSystem(_world));
        var tree = SystemTree.Describe(parallel);
        var spiky = new SystemTiming(
            "Spiky", typeof(object), SystemPhase.Update, 100, TimeSpan.FromSeconds(1),
            TimeSpan.FromMilliseconds(1), TimeSpan.Zero, TimeSpan.FromMilliseconds(10), TimeSpan.Zero,
            TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10));

        var findings = SystemAdvisor.CreateDefault().Analyze(tree, new[] { spiky });

        Assert.That(findings.Select(finding => finding.RuleId), Is.EqualTo(new[] { "ARCH-SYSTEM-UNSTABLE", "ARCH-SYSTEM-EXCLUSIVE" }));
    }

    [Test]
    public void AdvisorWorksWithoutMeasurements()
    {
        var tree = SystemTree.Describe(new ParallelGroup<float>("Parallel", new DeclaredSystem(_world), new OtherDeclaredSystem(_world)));

        Assert.That(SystemAdvisor.CreateDefault().Analyze(tree), Is.Empty);
    }
}
