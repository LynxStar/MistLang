using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class FlagElementFacts(TypeInterner interner) : IFlagElementFacts
{
    public bool IsArraySyntax(IFailureValue part)
    {
        return ((Expression)part).Node is ArrayLiteralExpressionPrimaryNode;
    }

    public bool IsEmpty(IFailureValue part)
    {
        return ((Expression)part).Node is ArrayLiteralExpressionPrimaryNode { Elements: null };
    }

    public int ArmCount(IFailureValue part)
    {
        return Selection(part)?.Arms.Count ?? -1;
    }

    public IFailureValue Arm(IFailureValue part, int index)
    {
        return Selection(part)!.Arms[index].Result;
    }

    private static SwitchExpression? Selection(IFailureValue part)
    {
        return part is ErrorExpression { Children: [SwitchExpression selection] } ? selection : part as SwitchExpression;
    }

    public int ElementCount(IFailureValue part)
    {
        return Elements(part).Count;
    }

    public IFailureValue Element(IFailureValue part, int index)
    {
        return Elements(part)[index];
    }

    private static IReadOnlyList<Expression> Elements(IFailureValue part)
    {
        return part switch
        {
            ArrayLiteralExpression array => array.Elements,
            FlagsLiteralExpression flags => flags.Elements,
            ErrorExpression failed => failed.Children,
            _ => [],
        };
    }

    public IEnumType? FlagsOf(IFailureValue part)
    {
        return FlagsTarget.Enum(part.Type, interner);
    }

    public bool IsFlagsLiteral(IFailureValue part)
    {
        return part is FlagsLiteralExpression;
    }

    public IMistType? ArrayElement(IFailureValue part)
    {
        return part is ArrayLiteralExpression array ? LiteralBinder.ArrayElementType(array.Type) : null;
    }

    public bool IsSwitch(IFailureValue part)
    {
        return part is SwitchExpression;
    }

    public bool Implicit(IFailureValue element, IMistType slot)
    {
        return ConversionClassifier.IsImplicit(element.Type, slot, interner);
    }

    public bool Constant(IFailureValue element, IMistType slot)
    {
        return ConstantConversion.Fits((Expression)element, slot);
    }

    public bool Tuple(IFailureValue element, IMistType slot)
    {
        return TupleLiteralConversion.Fits((Expression)element, slot, interner);
    }
}