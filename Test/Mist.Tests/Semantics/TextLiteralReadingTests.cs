using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TextLiteralReadingTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("x", "x")]
    [InlineData("\"\"", "")]
    [InlineData("\"a\\n\\\"b\"", "a\\n\\\"b")]
    [InlineData("`\\d+`", "\\d+")]
    public void BodyOnlyRemovesTheDelimitersWhenBothExist(string lexeme, string expected)
    {
        Assert.Equal(expected, TextLiteralReading.Body(lexeme));
    }

    [Theory]
    [InlineData("Standard", "Regex", true)]
    [InlineData("Other", "Regex", false)]
    [InlineData("Standard", "String", false)]
    [InlineData("Standard", "regex", false)]
    public void OnlyTheFullyQualifiedRegexTypeAcceptsTheShortcut(string space, string name, bool expected)
    {
        var type = new ClassType(name, space, null, null, null);

        Assert.Equal(expected, TextLiteralReading.IsRegex(type));
        Assert.Equal(expected ? @"\d+" : null, TextLiteralReading.RegexBody(@"\d+", type));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5)]
    public void ANonStringLiteralValueCannotBecomeARegex(object? value)
    {
        var type = new ClassType("Regex", "Standard", null, null, null);

        Assert.Null(TextLiteralReading.RegexBody(value, type));
    }
}