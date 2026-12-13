using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TupleConversionOperatorTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void TheBoundTupleParameterOutranksTheUnknownTupleParameter(bool implicitly, bool literal)
    {
        var f = new HandBuiltModel();
        var result = HandBuiltModel.Class("Result");
        var bound = new TypeParameter("A", 0, result.Scope, result);
        var source = new TypeParameter("T", 1, result.Scope, result);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(f.Type("Int32"), 1);
        var operand = Tuple(f, Local(source), number);
        var exactType = f.Interner.GetOrCreateTupleType([bound, number.Type]);
        var wideType = f.Interner.GetOrCreateTupleType([UnknownType.Instance, number.Type]);
        var wide = HandBuiltModel.Conversion(result, wideType, result, implicitly);
        var exact = HandBuiltModel.Conversion(result, exactType, result, implicitly);
        var value = literal ? (Expression)operand : Local(operand.Type);

        var choices = implicitly ? CastOperatorSelection.Implicit(value, result, f.Interner) : CastOperatorSelection.Best(value, result, f.Interner);

        Assert.Same(literal ? exact : wide, Assert.Single(choices).Operator);
    }

    [Fact]
    public void OnlyAnExplicitCastCanTakeAUserConversionInATupleArgument()
    {
        var f = new HandBuiltModel();
        var result = HandBuiltModel.Class("Result");
        var input = HandBuiltModel.Class("Input");
        var adapted = HandBuiltModel.Class("Adapted");
        _ = HandBuiltModel.Conversion(input, input, adapted);
        var number = HandBuiltModel.Literal(f.Type("Int32"), 1);
        var operand = Tuple(f, Local(input), number);
        var adaptedType = f.Interner.GetOrCreateTupleType([adapted, number.Type]);
        var otherType = f.Interner.GetOrCreateTupleType([f.Type("String"), number.Type]);
        _ = HandBuiltModel.Conversion(result, otherType, result);
        var convert = HandBuiltModel.Conversion(result, adaptedType, result);

        Assert.Empty(CastOperatorSelection.Implicit(operand, result, f.Interner));
        Assert.Same(convert, Assert.Single(CastOperatorSelection.Best(operand, result, f.Interner)).Operator);
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", type));
    }

    private static TupleLiteralExpression Tuple(HandBuiltModel f, Expression first, Expression second)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, second], [null, null],
            f.Interner.GetOrCreateTupleType([first.Type, second.Type]));
    }
}