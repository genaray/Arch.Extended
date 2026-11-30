using System.Globalization;
using Arch.Extended.Inspector.Analysis;
using Arch.Extended.Inspector.Analysis.Rules;
using NUnit.Framework;
using static Arch.Extended.Inspector.Tests.SnapshotFactory;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class AdvisorTests
{
    private readonly AdvisorOptions _options = new();

    [Test]
    public void LargeComponentRuleReportsOnlyComponentsAboveTheLimit()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Big), 72), Component(typeof(Position), 8) }, 100, 100));

        var findings = new LargeComponentRule(_options).Evaluate(new AdvisorContext(snapshot)).ToArray();

        Assert.That(findings, Has.Length.EqualTo(1));
        Assert.That(findings[0].Subject, Is.EqualTo(nameof(Big)));
        Assert.That(findings[0].Severity, Is.EqualTo(FindingSeverity.Warning));
    }

    [Test]
    public void FieldPaddingRuleEscalatesWithTheWastedMemory()
    {
        var padded = Component(typeof(PaddedBetweenLongs), 24, reorderSavings: 8);
        var small = Snapshot(Archetype(new[] { padded }, 10, 10));
        var large = Snapshot(Archetype(new[] { padded }, 100_000, 100_000));

        var rule = new FieldPaddingRule(_options);

        Assert.That(rule.Evaluate(new AdvisorContext(small)).Single().Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(rule.Evaluate(new AdvisorContext(large)).Single().Severity, Is.EqualTo(FindingSeverity.Warning));
    }

    [Test]
    public void FieldPaddingRuleIgnoresSmallSavings()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Position), 8, reorderSavings: 2) }, 10, 10));

        Assert.That(new FieldPaddingRule(_options).Evaluate(new AdvisorContext(snapshot)), Is.Empty);
    }

    [Test]
    public void ManagedComponentRuleEscalatesWithTheEntityCount()
    {
        var named = Component(typeof(Named), 8, containsReferences: true);
        var few = Snapshot(Archetype(new[] { named }, 10, 10));
        var many = Snapshot(Archetype(new[] { named }, 50_000, 50_000));

        var rule = new ManagedComponentRule(_options);

        Assert.That(rule.Evaluate(new AdvisorContext(few)).Single().Severity, Is.EqualTo(FindingSeverity.Info));
        Assert.That(rule.Evaluate(new AdvisorContext(many)).Single().Severity, Is.EqualTo(FindingSeverity.Warning));
    }

    [Test]
    public void ManagedComponentRuleIgnoresUnusedComponents()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Named), 8, containsReferences: true) }, 0, 585));

        Assert.That(new ManagedComponentRule(_options).Evaluate(new AdvisorContext(snapshot)), Is.Empty);
    }

    [Test]
    public void EmptyArchetypeRuleSumsTheRetainedMemory()
    {
        var position = Component(typeof(Position), 8);
        var snapshot = Snapshot(
            Archetype(new[] { position }, 0, 585),
            Archetype(new[] { position, Component(typeof(Velocity), 8) }, 0, 585),
            Archetype(new[] { position }, 10, 585));

        var finding = new EmptyArchetypeRule(_options).Evaluate(new AdvisorContext(snapshot)).Single();

        Assert.That(finding.Message, Does.StartWith("2 empty archetypes"));
        Assert.That(finding.Severity, Is.EqualTo(FindingSeverity.Info));
    }

    [Test]
    public void EmptyArchetypeRuleIsQuietWithoutEmptyArchetypes()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Position), 8) }, 10, 10));

        Assert.That(new EmptyArchetypeRule(_options).Evaluate(new AdvisorContext(snapshot)), Is.Empty);
    }

    [Test]
    public void SparseArchetypeRuleReportsArchetypesWithLowFill()
    {
        var position = Component(typeof(Position), 8);
        var snapshot = Snapshot(
            Archetype(new[] { position }, 1, 585),
            Archetype(new[] { position, Component(typeof(Velocity), 8) }, 500, 585),
            Archetype(new[] { Component(typeof(Tag), 1) }, 0, 1365));

        var finding = new SparseArchetypeRule(_options).Evaluate(new AdvisorContext(snapshot)).Single();

        Assert.That(finding.Message, Does.StartWith("1 archetype uses"));
        Assert.That(finding.Message, Does.Contain(nameof(Position)));
    }

    [Test]
    public void MessagesDoNotDependOnTheCurrentCulture()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Big), 72) }, 1_234_567, 1_234_567));
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");

            var finding = new LargeComponentRule(_options).Evaluate(new AdvisorContext(snapshot)).Single();

            Assert.That(finding.Message, Does.Contain("1,234,567 entities"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Test]
    public void AdvisorOrdersWarningsFirst()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Big), 72), Component(typeof(Named), 8, containsReferences: true) }, 100, 100));

        var findings = WorldAdvisor.CreateDefault().Analyze(snapshot);

        Assert.That(findings.Select(finding => finding.Severity), Is.Ordered.Descending);
        Assert.That(findings.Select(finding => finding.RuleId), Does.Contain("ARCH-LARGE-COMPONENT").And.Contain("ARCH-MANAGED-COMPONENT"));
    }

    [Test]
    public void AdvisorReportsNothingForAHealthyWorld()
    {
        var snapshot = Snapshot(Archetype(new[] { Component(typeof(Position), 8), Component(typeof(Velocity), 8) }, 585, 585));

        Assert.That(WorldAdvisor.CreateDefault().Analyze(snapshot), Is.Empty);
    }
}
