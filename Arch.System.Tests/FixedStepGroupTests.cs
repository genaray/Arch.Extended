using NUnit.Framework;

namespace Arch.System.Tests;

[TestFixture]
internal sealed class FixedStepGroupTests
{
    private const float Step = 0.1f;

    private List<string> _log = null!;

    [SetUp]
    public void SetUp()
    {
        _log = new List<string>();
    }

    private FixedStepGroup<float> CreateGroup(int maxSteps = 5)
    {
        return new FixedStepGroup<float>("Fixed", Step, elapsed => elapsed, Step, maxSteps, new TestSystem("A", _log));
    }

    private static void Frame(Group<float> group, float elapsed)
    {
        group.BeforeUpdate(in elapsed);
        group.Update(in elapsed);
        group.AfterUpdate(in elapsed);
    }

    [Test]
    public void ShortFrame_RunsNothing()
    {
        var group = CreateGroup();

        Frame(group, 0.05f);

        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void AccumulatedTime_RunsAFullStep()
    {
        var group = CreateGroup();

        Frame(group, 0.06f);
        Frame(group, 0.06f);

        Assert.That(_log, Is.EqualTo(new[] { "A.BeforeUpdate", "A.Update", "A.AfterUpdate" }));
    }

    [Test]
    public void LongFrame_RunsSeveralStepsWithTheStepData()
    {
        var system = new TestSystem("A", _log);
        var group = new FixedStepGroup<float>("Fixed", Step, elapsed => elapsed, Step, 5, system);

        Frame(group, 0.35f);

        Assert.That(_log.Count(entry => entry == "A.Update"), Is.EqualTo(3));
        Assert.That(system.LastData, Is.EqualTo(Step));
        Assert.That(group.Alpha, Is.EqualTo(0.5f).Within(0.01f));
    }

    [Test]
    public void VeryLongFrame_IsClampedAndDropsTheRemainingTime()
    {
        var group = CreateGroup(maxSteps: 2);

        Frame(group, 10f);

        Assert.That(_log.Count(entry => entry == "A.Update"), Is.EqualTo(2));
        Assert.That(group.Alpha, Is.LessThan(1f));
    }

    [Test]
    public void NonPositiveStep_Throws()
    {
        Assert.That(() => new FixedStepGroup<float>("Fixed", 0f, elapsed => elapsed, 0f), Throws.TypeOf<ArgumentOutOfRangeException>());
    }
}
