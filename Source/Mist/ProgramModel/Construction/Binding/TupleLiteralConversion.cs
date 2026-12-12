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
        Expression value, IMistType target, TypeInterner interner, Func<Expression, IMistType, bool?>? decideElement = null)
    {
        if(value is not TupleLiteralExpression literal || Slots(literal, target, interner) is not { } slots)
        {
            return false;
        }

        for(var i = 0; i < slots.Count; i++)
        {
            var element = literal.Elements[i];
            var slot = slots[i];
            if(!FitsElement(element, slot, interner, decideElement))
            {
                return false;
            }
        }

        return true;
    }

    public static IMistType? RefinementTarget(Expression element, IMistType slot, TypeInterner interner)
    {
        slot = ConversionClassifier.Normalized(slot, interner);

        // A conversion to another union arm does not prevent entry through the refined arm.
        return FitsRefinementBase(element, slot, interner)
            && (slot is UnionType || !ConversionClassifier.IsImplicit(element.Type, slot, interner))
                ? slot
                : null;
    }

    private static bool FitsElement(
        Expression element, IMistType slot, TypeInterner interner, Func<Expression, IMistType, bool?>? decideElement)
    {
        if(decideElement?.Invoke(element, slot) is { } decided)
        {
            return decided;
        }

        var kind = ConversionClassifier.Classify(element.Type, slot, interner);
        if(kind is ConversionKind.Identity or ConversionKind.Implicit or ConversionKind.Unclassified)
        {
            return true;
        }

        slot = ConversionClassifier.Normalized(slot, interner);
        return FitsRefinementBase(element, slot, interner)
            || (kind == ConversionKind.None && (FitsConstant(element, slot) || Fits(element, slot, interner, decideElement)));
    }

    private static bool FitsRefinementBase(Expression element, IMistType slot, TypeInterner interner)
    {
        return slot switch
        {
            UnionType union => union.Constituents.Any(constituent => FitsRefinementBase(element, constituent, interner)),
            RefinedType refined => ConversionClassifier.Classify(element.Type, ConversionRelation.Unrefined(refined), interner)
                is ConversionKind.Identity or ConversionKind.Implicit || ConstantConversion.Fits(element, refined),
            _ => false,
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