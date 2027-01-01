using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TupleLiteralLifetimeTransferTests
{
    [Fact]
    public void FreshRelevantElementIsHeldUntilLaterPropagationSucceeds()
    {
        var f = new LifetimeFragments();
        var fresh = f.New(1, f.Shared);
        var later = Propagation(f);
        var statement = new TupleDeconstructionStatement(
            [f.Local("a", f.Shared), f.Local("b", later.Type)], f.Tuple(fresh, later));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(statement));

        Assert.True(plan.HoldsOperand(fresh));
        Assert.Equal([new LifetimeMark(fresh, Owned: false, AtArgument: true)], plan.MarksAfter(later, atArgument: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FreshRelevantTargetDropsAtBlockExitWithOrWithoutLaterPropagation(bool propagates)
    {
        var f = new LifetimeFragments();
        var fresh = f.New(1, f.Shared);
        var target = f.Local("a", f.Shared);
        Expression later = propagates ? Propagation(f) : HandBuiltModel.Literal(f.Int32, 2);
        var statement = new TupleDeconstructionStatement([target, f.Local("b", later.Type)], f.Tuple(fresh, later));
        var inner = HandBuiltModel.Block(statement);
        var outer = HandBuiltModel.Block(inner);

        Assert.True(LifetimeOwners.Of(new FlowGraphs(), outer, null, null).IsHome(target, inner));
        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(new FlowGraphs(), outer).ReleaseOf(target));
    }

    [Fact]
    public void NamedRelevantElementKeepsOnlyItsOriginalCleanup()
    {
        var f = new LifetimeFragments();
        var source = f.Local("source", f.Shared);
        var declaration = Declare(source, f.New(1, f.Shared));
        var read = Ref(source);
        var target = f.Local("alias", f.Shared);
        var statement = new TupleDeconstructionStatement([target, f.Local("other", f.Shared)], f.Tuple(read, f.New(2, f.Shared)));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration, HandBuiltModel.Block(statement)));

        Assert.False(plan.HoldsOperand(read));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(target));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(declaration));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PropagatedElementFollowsTheResultSource(bool named)
    {
        var f = new LifetimeFragments();
        var shapes = new ResultModel();
        var result = shapes.Result(f.Shared, shapes.Text);
        var original = f.Local("original", result);
        var created = f.Call(new Method("Try", result, [], default));
        var element = shapes.Propagate(named ? Ref(original) : created, result);
        var target = f.Local("a", f.Shared);
        var later = Propagation(f);
        var statement = new TupleDeconstructionStatement([target, f.Local("b", later.Type)], f.Tuple(element, later));
        var body = named ? HandBuiltModel.Block(Declare(original, created), statement) : HandBuiltModel.Block(statement);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body);

        Assert.Equal(!named, plan.HoldsOperand(element));
        Assert.Equal(named ? LifetimeRelease.None : LifetimeRelease.AtExit, plan.ReleaseOf(target));
        Assert.Equal(named ? LifetimeRelease.AtExit : LifetimeRelease.None, plan.ReleaseOf(original));
    }

    [Theory]
    [InlineData("switch", true)]
    [InlineData("switch", false)]
    [InlineData("coalesce", true)]
    [InlineData("coalesce", false)]
    public void SelectedRelevantElementsHoldOnlyFreshLeavesUntilBinding(string kind, bool mixed)
    {
        var f = new LifetimeFragments();
        var original = f.Local("original", kind == "switch" ? f.Shared : new UnionType([f.Shared, f.Void]));
        var declaration = Declare(original, f.Call(new Method("Original", original.Type, [], default)));
        Expression first = mixed ? Ref(original) : f.Call(new Method("Make", original.Type, [], default));
        var second = f.New(2, f.Shared);
        var selection = kind == "switch" ? f.Selected(kind, first, second)
            : new CoalesceExpression(HandBuiltModel.Node(), first, second, f.Shared);
        var target = f.Local("a", f.Shared);
        var later = Propagation(f);
        var statement = new TupleDeconstructionStatement([target, f.Local("b", later.Type)], f.Tuple(selection, later));

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(declaration, HandBuiltModel.Block(statement)));

        Assert.Equal(!mixed, plan.HoldsOperand(first));
        Assert.True(plan.HoldsOperand(second));
        Assert.Contains(new LifetimeMark(second, Owned: false, AtArgument: true), plan.MarksAfter(later, atArgument: true));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(original));
        Assert.Equal(mixed ? LifetimeRelease.Guarded : LifetimeRelease.AtExit, plan.ReleaseOf(target));
        if(mixed)
        {
            Assert.Contains(new LifetimeMark(target, Owned: false), plan.MarksAfter(first));
            Assert.Contains(new LifetimeMark(target, Owned: true), plan.MarksAfter(second));
        }
    }

    private static ResultPropagationExpression Propagation(LifetimeFragments f)
    {
        var shapes = new ResultModel();
        var result = shapes.Result(shapes.Integer, shapes.Text);
        return shapes.Propagate(Ref(f.Local("outcome", result)), result);
    }

    [Fact]
    public void TupleElementsTransferCleanupFromOuterLocalsToTheirInnerTargets()
    {
        var fragments = new LifetimeFragments();
        var token = fragments.DisciplinedValue("struct", SubstructuralDiscipline.Linear);

        var leftSource = fragments.Local("leftSource", token);
        var rightSource = fragments.Local("rightSource", token);
        var leftTarget = fragments.Local("leftTarget", token);
        var rightTarget = fragments.Local("rightTarget", token);
        var leftParameter = Owned("left", token);
        var rightParameter = Owned("right", token);
        var leftDeclaration = Declare(leftSource, Ref(leftParameter));
        var rightDeclaration = Declare(rightSource, Ref(rightParameter));
        var declarations = HandBuiltModel.Block(leftDeclaration, rightDeclaration);
        var declarationMethod = fragments.Function("DeclareLocals", declarations, leftParameter, rightParameter);
        var withoutDeconstruction = LocalLifetimes.Plan(new FlowGraphs(), declarations, declarationMethod);

        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(leftDeclaration));
        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(rightDeclaration));

        var fromRight = Ref(rightSource);
        var fromLeft = Ref(leftSource);
        var inner = HandBuiltModel.Block(new TupleDeconstructionStatement(
            [leftTarget, rightTarget], fragments.Tuple(fromRight, fromLeft)));
        var outer = HandBuiltModel.Block(leftDeclaration, rightDeclaration, inner);
        var method = fragments.Function("TransferLocals", outer, leftParameter, rightParameter);

        var owners = LifetimeOwners.Of(new FlowGraphs(), outer, method, holder: null);
        var plan = LocalLifetimes.Plan(new FlowGraphs(), outer, method);

        Assert.Same(fromRight, owners.ElementOf(leftTarget));
        Assert.Same(fromLeft, owners.ElementOf(rightTarget));
        Assert.True(owners.IsHome(leftTarget, inner));
        Assert.True(owners.IsHome(rightTarget, inner));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(leftTarget));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(rightTarget));

        Assert.True(owners.IsHome(leftSource, outer));
        Assert.True(owners.IsHome(rightSource, outer));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(leftDeclaration));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(rightDeclaration));
    }
}