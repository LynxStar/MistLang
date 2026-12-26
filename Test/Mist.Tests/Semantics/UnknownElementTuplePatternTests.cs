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
        PrimaryPatternNode element = open switch
        {
            "unknown" => Typed(new UnknownSingleTypeRefSingleTypeRefNode()),
            "discard" => BindingFragments.At<DiscardPatternPrimaryPatternNode>(),
            "var" => Var("rest"),
            _ => Tuple(Named("String"), BindingFragments.At<DiscardPatternPrimaryPatternNode>()),
        };

        var bound = Bind(Tuple(Named("Int32"), element));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(bound.MatchesByElement);
        Assert.Same(UnknownType.Instance, bound.NarrowedType);
        Assert.Same(f.Built.Type("Int32"), Assert.IsAssignableFrom<ITupleType>(bound.TestedType).ElementTypes[0]);
    }

    [Fact]
    public void ElementsThatAllNameATypeAreTestedAsThatTuple()
    {
        var bound = Bind(Tuple(Named("Int32"), Named("String")));

        Assert.False(bound.MatchesByElement);
        Assert.Same(bound.TestedType, bound.NarrowedType);
    }

    private TuplePattern Bind(PrimaryPatternNode tuple)
    {
        return Assert.IsType<TuplePattern>(PatternBinder.Bind(Pattern(tuple), UnknownType.Instance, f.Binding, f.Builder));
    }

    private static TuplePositionalPatternPrimaryPatternNode Tuple(PrimaryPatternNode first, PrimaryPatternNode rest)
    {
        var tuple = BindingFragments.At<TuplePositionalPatternPrimaryPatternNode>();
        (tuple.First, tuple.Rest, tuple.Patterns) = (Pattern(first), Pattern(rest), []);
        return tuple;
    }

    private static BareTypePatternPrimaryPatternNode Named(string type)
    {
        return Typed(BindingFragments.TypeName(type).First);
    }

    private static BareTypePatternPrimaryPatternNode Typed(SingleTypeRefNode type)
    {
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = new TypeReferenceNode { First = type };
        return primary;
    }

    private static VarPatternPrimaryPatternNode Var(string name)
    {
        var primary = BindingFragments.At<VarPatternPrimaryPatternNode>();
        primary.Name = BindingFragments.Token(name);
        return primary;
    }

    private static PatternNode Pattern(PrimaryPatternNode primary)
    {
        return new()
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };
    }
}