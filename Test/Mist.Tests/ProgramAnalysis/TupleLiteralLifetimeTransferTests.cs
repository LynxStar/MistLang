using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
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

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(statement));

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

        Assert.True(LifetimeOwners.Of(outer, null, null).IsHome(target, inner));
        Assert.Equal(LifetimeRelease.AtExit, LocalLifetimes.Plan(outer).ReleaseOf(target));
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

        var plan = LocalLifetimes.Plan(HandBuiltModel.Block(declaration, HandBuiltModel.Block(statement)));

        Assert.False(plan.HoldsOperand(read));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(target));
        Assert.Equal(LifetimeRelease.AtExit, plan.ReleaseOf(declaration));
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
        var withoutDeconstruction = LocalLifetimes.Plan(declarations, declarationMethod);

        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(leftDeclaration));
        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(rightDeclaration));

        var fromRight = Ref(rightSource);
        var fromLeft = Ref(leftSource);
        var inner = HandBuiltModel.Block(new TupleDeconstructionStatement(
            [leftTarget, rightTarget], fragments.Tuple(fromRight, fromLeft)));
        var outer = HandBuiltModel.Block(leftDeclaration, rightDeclaration, inner);
        var method = fragments.Function("TransferLocals", outer, leftParameter, rightParameter);

        var owners = LifetimeOwners.Of(outer, method, holder: null);
        var plan = LocalLifetimes.Plan(outer, method);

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