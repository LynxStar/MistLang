using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class UnknownElementTuplePatternTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("unknown")]
    [InlineData("discard")]
    [InlineData("var")]
    [InlineData("nested")]
    public void AnElementLeftUnknownIsMatchedByElement(string open)
    {
        var element = open switch
        {
            "unknown" => "unknown",
            "discard" => "_",
            "var" => "var rest",
            _ => "(String, _)",
        };

        var bound = Bind($"(Int32, {element})");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(bound.MatchesByElement);
        Assert.Same(UnknownType.Instance, bound.NarrowedType);
        Assert.Same(f.Built.Type("Int32"), Assert.IsAssignableFrom<ITupleType>(bound.TestedType).ElementTypes[0]);
    }

    [Fact]
    public void ElementsThatAllNameATypeAreTestedAsThatTuple()
    {
        var bound = Bind("(Int32, String)");

        Assert.False(bound.MatchesByElement);
        Assert.Same(bound.TestedType, bound.NarrowedType);
    }

    private TuplePattern Bind(string text)
    {
        var tuple = ParsedSyntax.Parse(text, MistParser.WithPositions.ParsePattern);
        return Assert.IsType<TuplePattern>(PatternBinder.Bind(tuple, UnknownType.Instance, f.Binding, f.Builder));
    }
}