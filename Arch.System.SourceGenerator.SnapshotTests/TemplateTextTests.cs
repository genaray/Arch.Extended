using NUnit.Framework;

namespace Arch.System.SourceGenerator.Tests;

/// <summary>
///     Checks the helpers the templates of the generator are built with. The templates are raw string literals, so what they contain depends on the line endings the source file was saved with:
///     the output of the generator must be the same on a machine that checks the repository out with Windows line endings and on one that does not.
/// </summary>
[TestFixture]
public class TemplateTextTests
{
    [Test]
    public void Indent_KeepsBlankLinesEmpty_WhateverTheLineEndingsAre()
    {
        Assert.That("a\nb\n\nc".Indent(4), Is.EqualTo("a\n    b\n\n    c"));
        Assert.That("a\r\nb\r\n\r\nc".Indent(4), Is.EqualTo("a\n    b\n\n    c"));
    }

    [Test]
    public void Clean_RemovesLinesWithOnlyWhitespace_ButKeepsEmptyOnes()
    {
        Assert.That(TemplateText.Clean("a\r\n    \r\n\r\nb"), Is.EqualTo("a\n\nb"));
    }

    [Test]
    public void Block_OfATemplateWithWindowsLineEndings_KeepsItsBlankLines()
    {
        var body = "first;\r\n\r\nsecond;";

        var block = TemplateText.Clean(TemplateText.Block("void Method()", body));

        Assert.That(block, Is.EqualTo("void Method()\n{\n    first;\n\n    second;\n}"));
    }
}
