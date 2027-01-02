using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructorRankingTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType owner = HandBuiltModel.Class("Made");
    private readonly AbstractType left = new("Left", "Probe", new Scope(null), null, null);
    private readonly AbstractType right = new("Right", "Probe", new Scope(null), null, null);
    private readonly ClassType both = HandBuiltModel.Class("Both");
    private readonly ClassType array = new("Array<,>", "Standard", new Scope(null), null, null);

    public ConstructorRankingTests()
    {
        both.BaseAbstractTypes.AddRange([left, right]);
    }

    private IMistType Type(string written)
    {
        return written switch
        {
            "left" => left,
            "right" => right,
            "both" => both,
            _ when written.EndsWith("[]", StringComparison.Ordinal) => new ConstructedType(array, [Type(written[..^2]), built.Interner.GetOrCreateUnknownValue(built.Type("Int32"))]),
            _ when written.StartsWith('(') => new TupleType([Type(written[1..^1])]),
            _ when written.StartsWith("fn ", StringComparison.Ordinal) => new FunctionType([both], Type(written[3..])),
            _ => built.Type(written),
        };
    }

    private OverloadChoice<Constructor> Rank(List<Constructor> matching, string argument, Func<IMistType, bool>? accepts = null)
    {
        return OverloadResolution.RankConstructors(
            matching, [HandBuiltModel.Literal(Type(argument))], receiver: null, built.Interner, accepts is null ? null : (_, target) => accepts(target));
    }

    private Constructor Taking(string parameter)
    {
        return new Constructor("Made", owner, [new Parameter("held", Type(parameter))], DeclarationFragments.Public);
    }

    [Theory]
    [InlineData("Int32", "Int32", "Int64")]
    [InlineData("Int32", "Int64", "Double")]
    [InlineData("String", "both[]", "left[]")]
    [InlineData("String", "(both)", "(left)")]
    [InlineData("String", "fn both", "fn left")]
    [InlineData("String", "fn left", "fn Void")]
    public void TheNarrowerTargetIsChosenInEitherOrder(string argument, string chosen, string other)
    {
        var (expected, rival) = (Taking(chosen), Taking(other));

        Assert.Same(expected, Rank([expected, rival], argument).Selected);
        Assert.Same(expected, Rank([rival, expected], argument).Selected);
    }

    [Theory]
    [InlineData("left", "right")]
    [InlineData("left[]", "right[]")]
    [InlineData("fn left", "fn right")]
    public void UnrelatedTargetsAreAmbiguousInDeclarationOrder(string first, string second)
    {
        List<Constructor> matching = [Taking(first), Taking(second)];

        var choice = Rank(matching, "both");

        Assert.Null(choice.Selected);
        Assert.Equal(matching, choice.Ambiguous);
        Assert.Empty(choice.Unresolvable);
    }

    [Fact]
    public void ARefusedTargetLeavesTheOtherConstructorAlone()
    {
        var (refused, kept) = (Taking("left"), Taking("right"));

        Assert.Same(kept, Rank([refused, kept], "both", target => !ReferenceEquals(target, left)).Selected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NoConstructorLeftIsAnArityFailureOnlyWhereNoneMatched(bool matched)
    {
        List<Constructor> matching = matched ? [Taking("left"), Taking("right")] : [];

        var choice = Rank(matching, "both", _ => false);

        Assert.Null(choice.Selected);
        Assert.Equal(!matched, choice.NoArityMatch);
        Assert.Equal(matching, choice.Unresolvable);
        Assert.Empty(choice.Ambiguous);
    }
}