using Arch.Extended.Inspector.Layout;
using NUnit.Framework;

namespace Arch.Extended.Inspector.Tests;

[TestFixture]
internal sealed class StructLayoutAnalyzerTests
{
    [TestCase(typeof(PaddedBetweenLongs), 24, 16)]
    [TestCase(typeof(PaddedBetweenInts), 16, 12)]
    [TestCase(typeof(PackedByDeclaration), 16, 16)]
    [TestCase(typeof(WithEnum), 8, 8)]
    [TestCase(typeof(Position), 8, 8)]
    public void ReportsActualAndOptimalSize(Type type, int actual, int optimal)
    {
        var layout = StructLayoutAnalyzer.Analyze(type);

        Assert.That(layout, Is.Not.Null);
        Assert.That(layout!.ActualSize, Is.EqualTo(actual));
        Assert.That(layout.OptimalSize, Is.EqualTo(optimal));
        Assert.That(layout.ReorderSavings, Is.EqualTo(actual - optimal));
    }

    [Test]
    public void MeasuresNestedStructsByTheirAlignment()
    {
        var layout = StructLayoutAnalyzer.Analyze(typeof(WithNestedStruct));

        Assert.That(layout, Is.Not.Null);
        Assert.That(layout!.Alignment, Is.EqualTo(4));
        Assert.That(layout.ActualSize, Is.EqualTo(16));
        Assert.That(layout.OptimalSize, Is.EqualTo(12));
    }

    [TestCase(typeof(Named))]
    [TestCase(typeof(Tag))]
    [TestCase(typeof(int))]
    [TestCase(typeof(SmallKind))]
    [TestCase(typeof(string))]
    public void ReturnsNullIfTheLayoutCanNotBeAnalyzed(Type type)
    {
        Assert.That(StructLayoutAnalyzer.Analyze(type), Is.Null);
    }

    [TestCase(typeof(Named), true)]
    [TestCase(typeof(Position), false)]
    [TestCase(typeof(Tag), false)]
    [TestCase(typeof(WithNestedStruct), false)]
    [TestCase(typeof(string), true)]
    public void DetectsReferences(Type type, bool expected)
    {
        Assert.That(StructLayoutAnalyzer.ContainsReferences(type), Is.EqualTo(expected));
    }
}
