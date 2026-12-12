using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleLiteralConversion
{
    public static IReadOnlyList<IMistType>? Slots(TupleLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return ConversionClassifier.Normalized(target, interner) is ITupleType tuple
            && tuple.ElementTypes.Count == literal.Elements.Count
            && !tuple.ElementTypes.Any(element => element is SpreadType)
                ? tuple.ElementTypes
                : null;
    }

    public static bool Fits(
        Expression value, IMistType target, TypeInterner interner, Func<Expression, IMistType, bool>? permits = null)
    {
        if(value is not TupleLiteralExpression literal || Slots(literal, target, interner) is not { } slots)
        {
            return false;
        }

        for(var i = 0; i < slots.Count; i++)
        {
            var element = literal.Elements[i];
            var slot = slots[i];
            if(!FitsElement(element, slot, interner, permits))
            {
                return false;
            }
        }

        return true;
    }

    private static bool FitsElement(
        Expression element, IMistType slot, TypeInterner interner, Func<Expression, IMistType, bool>? permits)
    {
        if(permits?.Invoke(element, slot) == false)
        {
            return false;
        }

        return ConversionClassifier.Classify(element.Type, slot, interner) switch
        {
            ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified => true,
            ConversionKind.Explicit => false,
            _ => FitsConstant(element, ConversionClassifier.Normalized(slot, interner)) || Fits(element, slot, interner, permits),
        };
    }

    // A constant narrowing conversion cannot stand in for a separate proof of a refinement predicate.
    private static bool FitsConstant(Expression element, IMistType slot)
    {
        return slot switch
        {
            RefinedType => false,
            UnionType union => union.Constituents.Any(constituent => FitsConstant(element, constituent)),
            _ => ConstantConversion.Fits(element, slot),
        };
    }
}