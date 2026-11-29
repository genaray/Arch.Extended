using System.Runtime.InteropServices;
using Arch.Extended.Inspector.Layout;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

public struct HoldsReference
{
    public int Count;
    public object? Owner;
}

public struct FlagThenPosition
{
    public byte Flag;
    public Position Where;
}

[StructLayout(LayoutKind.Explicit)]
public struct Overlapping
{
    [FieldOffset(0)]
    public int Whole;

    [FieldOffset(0)]
    public float Same;

    [FieldOffset(8)]
    public long Far;
}

public struct PropertyOnly
{
    public int Health { get; set; }
}

public struct Marker
{
}

[TestFixture]
internal sealed class StructLayoutMapperTests
{
    private static StructLayout Map(Type type)
    {
        return StructLayoutMapper.Map(type)!;
    }

    [Test]
    public void FindsWhereTheRuntimePutsEveryField()
    {
        var layout = Map(typeof(PaddedBetweenLongs));

        Assert.That(layout.Size, Is.EqualTo(24));
        Assert.That(layout.Fields.Select(field => (field.Name, field.Offset, field.Size)), Is.EqualTo(new[] { ("First", 0, 1), ("Second", 8, 8), ("Third", 16, 1) }));
    }

    [Test]
    public void FindsTheBytesNoFieldUses()
    {
        var layout = Map(typeof(PaddedBetweenLongs));

        Assert.That(layout.Gaps, Is.EqualTo(new[] { new LayoutGap(1, 7), new LayoutGap(17, 7) }), "between the first two fields and at the end");
        Assert.That(layout.PaddingBytes, Is.EqualTo(14));
    }

    [Test]
    public void FindsPaddingAtTheEnd()
    {
        var layout = Map(typeof(HoldsReference));

        Assert.That(layout.Size, Is.EqualTo(16));
        Assert.That(layout.PaddingBytes, Is.EqualTo(4), "an int and a reference");
        Assert.That(layout.Gaps.Single().Offset + layout.Gaps.Single().Size, Is.EqualTo(16));
    }

    [Test]
    public void AsksTheRuntimeSoReferencesAreWhereTheRuntimePutsThem()
    {
        var layout = Map(typeof(HoldsReference));

        var reference = layout.Fields.Single(field => field.Name == nameof(HoldsReference.Owner));
        Assert.That(reference.IsReference, Is.True);
        Assert.That(reference.Size, Is.EqualTo(IntPtr.Size));
        Assert.That(layout.Fields.Single(field => field.Name == nameof(HoldsReference.Count)).IsReference, Is.False);
        Assert.That(layout.ContainsReferences, Is.True);
        Assert.That(layout.Fields.OrderBy(field => field.Offset).First(), Is.SameAs(reference), "the runtime puts references first, the declaration order says otherwise");
    }

    [Test]
    public void MapsStructsInsideStructsWithOffsetsRelativeToTheirOwner()
    {
        var layout = Map(typeof(FlagThenPosition));

        var where = layout.Fields.Single(field => field.Name == nameof(FlagThenPosition.Where));
        Assert.That(where.Offset, Is.EqualTo(4));
        Assert.That(where.Size, Is.EqualTo(8));
        Assert.That(where.Inner!.Fields.Select(field => (field.Name, field.Offset)), Is.EqualTo(new[] { ("X", 0), ("Y", 4) }));
        Assert.That(layout.Gaps, Is.EqualTo(new[] { new LayoutGap(1, 3) }));
    }

    [Test]
    public void StopsLookingIntoStructsAtTheDepthLimit()
    {
        var level = Map(typeof(TooDeep));
        var depth = 0;
        while (level.Fields.SingleOrDefault()?.Inner is { } inner)
        {
            depth++;
            level = inner;
        }

        Assert.That(depth, Is.EqualTo(StructLayoutMapper.MaxDepth - 1));
        Assert.That(level.Fields.Single().Inner, Is.Null);
    }

    [Test]
    public void FieldsThatOverlapDoNotMakeGapsOfTheirOverlap()
    {
        var layout = Map(typeof(Overlapping));

        Assert.That(layout.Size, Is.EqualTo(16));
        Assert.That(layout.Gaps, Is.EqualTo(new[] { new LayoutGap(4, 4) }), "the int and the float lie on the same bytes");
    }

    [Test]
    public void CallsAFieldBehindAPropertyLikeTheProperty()
    {
        Assert.That(Map(typeof(PropertyOnly)).Fields.Single().Name, Is.EqualTo("Health"));
    }

    [Test]
    public void AStructWithoutFieldsHasNoGaps()
    {
        var layout = Map(typeof(Marker));

        Assert.That(layout.Fields, Is.Empty);
        Assert.That(layout.Gaps, Is.Empty);
        Assert.That(layout.PaddingBytes, Is.Zero);
    }

    [TestCase(typeof(string))]
    [TestCase(typeof(int))]
    [TestCase(typeof(Mode))]
    [TestCase(typeof(List<>))]
    [TestCase(typeof(Nullable<>))]
    public void HasNothingToSayAboutWhatIsNoStructOrCanNotBeAskedFor(Type type)
    {
        Assert.That(StructLayoutMapper.Map(type), Is.Null);
    }

    [Test]
    public void MapsClosedGenericStructs()
    {
        var layout = Map(typeof(KeyValuePair<int, long>));

        Assert.That(layout.Size, Is.EqualTo(16));
        Assert.That(layout.Fields, Has.Count.EqualTo(2));
    }

    [Test]
    public void ThreeElementsOfTwentyFourBytesDoNotDivideACacheLine()
    {
        var layout = new StructLayout(24, Array.Empty<FieldLayout>(), Array.Empty<LayoutGap>());

        Assert.That(layout.FitsCacheLines, Is.False);
        Assert.That(layout.ElementsPerCacheLine, Is.EqualTo(2));
        Assert.That(new StructLayout(16, Array.Empty<FieldLayout>(), Array.Empty<LayoutGap>()).FitsCacheLines, Is.True);
        Assert.That(new StructLayout(72, Array.Empty<FieldLayout>(), Array.Empty<LayoutGap>()).ElementsPerCacheLine, Is.Zero, "one element is larger than a line");
    }

    [Test]
    public void ComponentsOfTheWorldCarryTheirLayout()
    {
        using var world = Arch.Core.World.Create();
        world.Create(new PaddedBetweenLongs());

        var component = WorldSnapshotter.Capture(world).Components.Single().Component;

        Assert.That(component.Layout!.Size, Is.EqualTo(24));
        Assert.That(component.ReorderSavings, Is.EqualTo(8));
    }
}
