using System.Reflection;
using Mist.Common.Source;

namespace Mist.Tests.Common.SourceText;

[Trait("Tier", "1")]
public sealed class SourceCoordinatesDecisionTests
{
    [Theory]
    [InlineData("", new[] { 0 })]
    [InlineData("\r\r\n\n\r", new[] { 0, 1, 3, 4, 5 })]
    [InlineData("\U0001F600\n\t\u2028x", new[] { 0, 3 })]
    public void IndexIncludesOnlyCompleteLineBreaks(string text, int[] expected)
    {
        Assert.Equal(expected, SourceCoordinates.Index(text));
    }

    [Theory]
    [InlineData(0, 3, 1, 1, 2, 1)]
    [InlineData(7, 2, 3, 1, 1, 3)]
    [InlineData(8, 10, 3, 2, 3, 4)]
    public void EachEndpointUsesItsPrecedingOrEqualStart(int start, int end, int startLine, int startColumn, int endLine, int endColumn)
    {
        var result = Assert.IsType<SourceCoordinateSpan>(SourceCoordinates.Project([0, 3, 7], start, end));
        Assert.Equal((startLine, startColumn), (result.Start.Line, result.Start.Column));
        Assert.Equal((endLine, endColumn), (result.End.Line, result.End.Column));
    }

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesCoordinates()
    {
        var target = typeof(SourceCoordinatesDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var helper = typeof(SourceCoordinates);
        Assert.Equal(target, helper.Assembly.GetName().Name);
        if(target == "MistProgramModel")
        {
            Assert.Null(typeof(SourceSpan).Assembly.GetType(helper.FullName!));
        }
    }
}