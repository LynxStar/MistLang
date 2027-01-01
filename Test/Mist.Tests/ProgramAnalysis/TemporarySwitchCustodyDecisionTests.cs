using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TemporarySwitchCustodyDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("call", false, false, true)]
    [InlineData("new", false, false, true)]
    [InlineData("switch", false, false, true)]
    [InlineData("coalesce", false, false, true)]
    [InlineData("local", false, false, false)]
    [InlineData("mixed-selection", false, false, false)]
    [InlineData("ordinary-selection", false, false, true)]
    [InlineData("call", true, false, false)]
    [InlineData("call", false, true, false)]
    [InlineData("switch", false, true, false)]
    public void OnlyPlainGuardedBindingsOfTemporaryValuesCanResumeAtALaterTest(string source, bool moves, bool discard, bool expected)
    {
        var local = f.Local("source", f.Token, OwnershipKind.Owned);
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = source switch
        {
            "new" => f.New(1),
            "switch" => f.Selected(source, f.New(1), f.New(2)),
            "coalesce" => new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token),
            "local" => Ref(local),
            "mixed-selection" => f.Selected("switch", f.New(1), Ref(local)),
            "ordinary-selection" => f.Selected("switch", f.Call(new Method("MakeUnion", new UnionType([f.Token, f.Int32]), [], default)), HandBuiltModel.Literal(f.Int32, 0)),
            _ => f.Call(f.Make),
        };
        var first = new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("first")) { MovesScrutinee = moves };
        Pattern next = discard ? new CatchAllPattern(HandBuiltModel.Node(), f.Token, null) : new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("next"));
        var arms = new SwitchArm[]
        {
            new(HandBuiltModel.Node(), first, f.Condition(), HandBuiltModel.Literal(f.Int32, 1)),
            new(HandBuiltModel.Node(), next, null, HandBuiltModel.Literal(f.Int32, 2)),
        };
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee, arms, f.Int32);

        Assert.Equal(expected, new PatternBindings(new FlowGraphs(), _ => true, type => ReferenceEquals(type, f.Token), _ => null).ResumesTemporary(choice));
        Assert.False(new PatternBindings(new FlowGraphs(), _ => false, type => ReferenceEquals(type, f.Token), _ => null).ResumesTemporary(choice));
    }

    [Fact]
    public void AGuardedPropertyPatternThatBindsATemporaryResumesAtALaterTestAsATypeTestDoes()
    {
        var first = new PropertyPattern(HandBuiltModel.Node(), f.Token, [], f.Local("first"));
        var next = new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("next"));
        var choice = new SwitchExpression(HandBuiltModel.Node(), f.Call(f.Make),
        [
            new SwitchArm(HandBuiltModel.Node(), first, f.Condition(), HandBuiltModel.Literal(f.Int32, 1)),
            new SwitchArm(HandBuiltModel.Node(), next, null, HandBuiltModel.Literal(f.Int32, 2)),
        ], f.Int32);

        Assert.True(new PatternBindings(new FlowGraphs(), _ => true, type => ReferenceEquals(type, f.Token), _ => null).ResumesTemporary(choice));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGuardedBindingWithoutADropResumesOnlyIfItIsOwned(bool owned)
    {
        var other = f.Box;
        var union = new UnionType([f.Token, other]);
        var make = new Method("MakeUnion", union, [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = f.Selected("switch", f.Call(make), f.Call(make));
        var first = new TypeTestPattern(HandBuiltModel.Node(), other, f.Local("first", other));
        var last = new TypeTestPattern(HandBuiltModel.Node(), f.Token, f.Local("last"));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), first, f.Condition(), HandBuiltModel.Literal(f.Int32, 1)),
            new SwitchArm(HandBuiltModel.Node(), last, null, HandBuiltModel.Literal(f.Int32, 2)),
        ], f.Int32);

        Assert.Equal(owned, new PatternBindings(new FlowGraphs(), _ => true, type => ReferenceEquals(type, f.Token) || (owned && ReferenceEquals(type, other)), _ => null).ResumesTemporary(choice));
    }
}