using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class HeldOperandDecisionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ANamedArgumentStaysWithItsLocal(bool linear, bool wrapped)
    {
        var f = new LifetimeFragments();
        var shapes = new ResultModel();
        var type = linear ? f.Token : f.Shared;
        var named = Ref(f.Local("named", type));
        Expression argument = wrapped
            ? new ResultConstructionExpression(HandBuiltModel.Node(), named, shapes.Result(type, shapes.Text), ResultCase.Success)
            : named;
        var keep = new Method("Keep", f.Void, [new Parameter("s", argument.Type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        Assert.Empty(HeldOperands.Of(new FlowGraphs(), f.Call(keep, argument, f.Call(f.Risky))));
    }
}