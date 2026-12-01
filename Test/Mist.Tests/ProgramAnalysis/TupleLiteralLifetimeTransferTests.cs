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
    public void TupleElementsTransferCleanupFromOuterLocalsToTheirInnerTargets()
    {
        var fragments = new LifetimeFragments();
        var token = fragments.DisciplinedValue("struct", SubstructuralDiscipline.Linear);

        var leftSource = fragments.Local("leftSource", token);
        var rightSource = fragments.Local("rightSource", token);
        var leftTarget = fragments.Local("leftTarget", token);
        var rightTarget = fragments.Local("rightTarget", token);
        var leftDeclaration = Declare(leftSource, new DefaultExpression(HandBuiltModel.Node(), token));
        var rightDeclaration = Declare(rightSource, new DefaultExpression(HandBuiltModel.Node(), token));
        var withoutDeconstruction = LocalLifetimes.Plan(HandBuiltModel.Block(leftDeclaration, rightDeclaration));

        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(leftDeclaration));
        Assert.Equal(LifetimeRelease.AtExit, withoutDeconstruction.ReleaseOf(rightDeclaration));

        var fromRight = Ref(rightSource);
        var fromLeft = Ref(leftSource);
        var inner = HandBuiltModel.Block(new TupleDeconstructionStatement(
            [leftTarget, rightTarget], fragments.Tuple(fromRight, fromLeft)));
        var outer = HandBuiltModel.Block(leftDeclaration, rightDeclaration, inner);

        var owners = LifetimeOwners.Of(outer, method: null, holder: null);
        var plan = LocalLifetimes.Plan(outer);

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