using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleLiteralConversion
{
    public static IReadOnlyList<IMistType>? Slots(TupleLiteralExpression literal, IMistType target, TypeInterner interner)
    {
        return Slots(literal.Elements.Count, target, interner);
    }

    public static IReadOnlyList<IMistType>? Slots(int arity, IMistType target, TypeInterner interner)
    {
        return ConversionClassifier.Normalized(target, interner) is ITupleType tuple
            && tuple.ElementTypes.Count == arity
            && !tuple.ElementTypes.Any(element => element is SpreadType)
                ? tuple.ElementTypes
                : null;
    }

    internal static bool HasSlots(int arity, IMistType target, TypeInterner interner)
    {
        return ConversionClassifier.Normalized(target, interner) is UnionType union
            ? union.Constituents.Any(part => Slots(arity, part, interner) is not null)
            : Slots(arity, target, interner) is not null;
    }

    public static bool Fits(
        Expression value, IMistType target, TypeInterner interner, Func<Expression, IMistType, bool?>? decideElement = null)
    {
        return value is TupleLiteralExpression literal && Target(literal, target, interner, decideElement) is not null;
    }

    public static IMistType? Target(
        TupleLiteralExpression literal, IMistType target, TypeInterner interner,
        Func<Expression, IMistType, bool?>? decideElement = null, ILambdaTrials? lambdas = null)
    {
        if(ConversionClassifier.Normalized(target, interner) is not UnionType union)
        {
            return FitsSlots(literal, target, interner, decideElement, lambdas) ? target : null;
        }

        var candidates = union.Constituents.Where(part => FitsSlots(literal, part, interner, decideElement, lambdas)).ToList();
        return candidates.Find(part => ConversionRelation.IsIdentity(literal.Type, part))
            ?? candidates.Find(part => candidates.All(other => ReferenceEquals(part, other)
                || Compare(literal, part, other, interner, lambdas) < 0));
    }

    public static int Compare(
        TupleLiteralExpression tuple, IMistType left, IMistType right, TypeInterner interner, ILambdaTrials? lambdas = null)
    {
        if(ConversionRelation.IsIdentity(tuple.Type, left) || ConversionRelation.IsIdentity(tuple.Type, right)
            || Slots(tuple, left, interner) is not { } leftSlots
            || Slots(tuple, right, interner) is not { } rightSlots)
        {
            return OverloadResolution.CompareConversions(tuple.Type, left, right);
        }

        var better = 0;
        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            var element = tuple.Elements[i];
            var comparison = element switch
            {
                TupleLiteralExpression nested => Compare(nested, leftSlots[i], rightSlots[i], interner, lambdas),
                UnboundLambdaExpression lambda when lambdas is not null => lambdas.Compare(lambda, leftSlots[i], rightSlots[i]),
                _ => CompareElement(element.Type, leftSlots[i], rightSlots[i], interner),
            };
            if(comparison != 0)
            {
                if(better != 0 && better != comparison)
                {
                    return 0;
                }

                better = comparison;
            }
        }

        return better;
    }

    private static int CompareElement(IMistType argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var comparison = OverloadResolution.CompareConversions(argument, left, right);
        if(comparison != 0 || (left is not TypeParameter && right is not TypeParameter))
        {
            return comparison;
        }

        var leftReachesRight = ConversionClassifier.IsFree(left, right, interner);
        var rightReachesLeft = ConversionClassifier.IsFree(right, left, interner);
        return leftReachesRight == rightReachesLeft ? 0 : leftReachesRight ? -1 : 1;
    }

    private static bool FitsSlots(
        TupleLiteralExpression literal, IMistType target, TypeInterner interner,
        Func<Expression, IMistType, bool?>? decideElement, ILambdaTrials? lambdas)
    {
        if(Slots(literal, target, interner) is not { } slots)
        {
            return false;
        }

        for(var i = 0; i < slots.Count; i++)
        {
            var element = literal.Elements[i];
            var slot = slots[i];
            if(!FitsElement(element, slot, interner, decideElement, lambdas))
            {
                return false;
            }
        }

        return true;
    }

    public static IMistType? RefinementTarget(Expression element, IMistType slot, TypeInterner interner)
    {
        slot = ConversionClassifier.Normalized(slot, interner);

        return FitsRefinementBase(element, slot, interner)
            && (slot is UnionType || !ConversionClassifier.IsImplicit(element.Type, slot, interner))
                ? slot
                : null;
    }

    internal static bool FitsElement(
        Expression element, IMistType slot, TypeInterner interner,
        Func<Expression, IMistType, bool?>? decideElement = null, ILambdaTrials? lambdas = null)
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
            || (kind == ConversionKind.None && (FitsConstant(element, slot)
                || (element is TupleLiteralExpression nested && Target(nested, slot, interner, decideElement, lambdas) is not null)));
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