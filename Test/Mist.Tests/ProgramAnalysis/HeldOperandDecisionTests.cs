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
    [InlineData(false)]
    [InlineData(true)]
    public void ANamedRelevantArgumentStaysWithItsLocal(bool wrapped)
    {
        var f = new LifetimeFragments();
        var shapes = new ResultModel();
        var named = Ref(f.Local("shared", f.Shared));
        Expression argument = wrapped
            ? new ResultConstructionExpression(HandBuiltModel.Node(), named, shapes.Result(f.Shared, shapes.Text), ResultCase.Success)
            : named;
        var keep = new Method("Keep", f.Void, [new Parameter("s", argument.Type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        Assert.Empty(HeldOperands.Of(f.Call(keep, argument, f.Call(f.Risky))));
    }
}