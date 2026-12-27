using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class PatternHandoffLifetimePlanTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TheFailedPathOfAnIfEndsTheBindingOnlyWhereTheConditionDidNotMatch(bool negated, bool ends)
    {
        var f = new LifetimeFragments();
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var scrutinee = Ref(source);
        var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
        Expression condition = negated ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, test, f.Boolean) : test;
        var branch = new IfStatement(condition, HandBuiltModel.Block(), HandBuiltModel.Block());
        var handoff = new PatternHandoff(new MovingPatternSite(pattern, binding, scrutinee, test, branch), source, Temporary: false);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        plan.Bind(handoff);

        Assert.Equal(ends, plan.EndsOnFailure(handoff));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyTheMatchedPathHandsTheSourceToTheBinding(bool matched)
    {
        var f = new LifetimeFragments();
        var source = f.Local("source", f.Optional(f.Token), OwnershipKind.Owned);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var scrutinee = Ref(source);
        var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var handoff = new PatternHandoff(new MovingPatternSite(pattern, binding, scrutinee, test, branch), source, Temporary: false);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Bind(handoff);
        var step = matched ? new FlowStep(FlowStepKind.Bind, pattern, binding) : new FlowStep(FlowStepKind.Assume, test, Holds: false);

        Assert.Same(matched ? handoff : null, plan.Handoff(step));
        Assert.Null(plan.Handoff(new FlowStep(FlowStepKind.Run, pattern)));
    }

    [Fact]
    public void ASourceKeepsALiveFlagEvenWhenItsBindingAlwaysMovesOut()
    {
        var f = new LifetimeFragments();
        var source = f.Local("source", f.Token, OwnershipKind.Owned);
        var scrutinee = Ref(source);
        var binding = f.Local("binding", f.Token, OwnershipKind.Owned);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), f.Token, binding) { MovesScrutinee = true };
        var test = new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Boolean);
        var branch = new IfStatement(test, HandBuiltModel.Block(), null);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Cover(source);
        plan.Cover(binding);
        plan.Bind(new PatternHandoff(new MovingPatternSite(pattern, binding, scrutinee, test, branch), source, Temporary: false));

        Assert.True(plan.NeedsFlag(source));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(binding));
    }
}