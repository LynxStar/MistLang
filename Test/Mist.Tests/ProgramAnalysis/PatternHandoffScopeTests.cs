using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternHandoffScopeTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void TheInitializerBindingEndsInItsDeclaration()
    {
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var test = Moving(Ref(source));
        var declaration = Declare(f.Local("matched", f.Boolean), test);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(Declare(source, f.New(1)), declaration));

        var handoff = Assert.Single(plan.Bound(declaration));
        Assert.Same(handoff, plan.Taken(test));
        Assert.Same(source, handoff.Holder);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
    }

    [Theory]
    [InlineData("coalesce")]
    [InlineData("switch")]
    public void ASelectionOfFreshValuesHoldsTheResultUntilALaterMatch(string selection)
    {
        var maybe = new Method("Maybe", f.Optional(f.Token), [], new MemberModifiers { IsStatic = true, IsOwned = true });
        var scrutinee = selection == "coalesce"
            ? new CoalesceExpression(HandBuiltModel.Node(), f.Call(maybe), f.New(2), f.Token)
            : f.Selected(selection, f.New(1), f.New(2));
        var test = Moving(scrutinee);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(branch));

        var handoff = Assert.Single(plan.Bound(branch));
        Assert.Same(scrutinee, handoff.Holder);
        Assert.True(handoff.Temporary);
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(handoff.Site.Binding));
    }

    private IsPatternExpression Moving(Expression scrutinee)
    {
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        return new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
    }
}