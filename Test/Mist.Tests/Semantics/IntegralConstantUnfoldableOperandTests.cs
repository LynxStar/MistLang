using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// An operation folds only when both of its operands do: a zero on either side does not make a product
/// with a runtime value constant.
/// </summary>
[Trait("Tier", "1")]
public sealed class IntegralConstantUnfoldableOperandTests
{
    [Fact]
    public void ZeroTimesALocal_IsNoConstant()
    {
        var int32 = new HandBuiltModel().Type("Int32");
        var local = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", int32));
        var product = new BinaryExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(int32, 0), BinaryOperatorKind.Multiply, local, int32);

        Assert.Null(IntegralConstant.Fold(product));
    }
}