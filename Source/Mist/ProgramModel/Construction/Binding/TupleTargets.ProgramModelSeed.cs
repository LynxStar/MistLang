using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum ElementConversion
{
    Identity,
    Implicit,
    Explicit,
    None,
    Unclassified
}

internal interface ITupleElements
{
    bool IsTuple(IFailureValue value);
    bool IsLambda(IFailureValue value);
    IReadOnlyList<IFailureValue> ElementsOf(IFailureValue tuple);
    bool AwaitsTarget(IMistType written);
}

internal interface ITupleFacts : ITupleElements
{
    IRankingRelations Relations { get; }
    IMistType Normalized(IMistType written);
    bool IsSpread(IMistType element);
    bool IsFree(IMistType source, IMistType target);
    bool IsImplicit(IMistType source, IMistType target);
    ElementConversion Classify(IMistType source, IMistType target);
    IMistType Unrefined(IRefinedType refined);
    bool ConstantFits(IFailureValue value, IMistType target);
}

internal interface ITupleElementRule
{
    bool? Decide(IFailureValue element, IMistType slot);
}

internal interface ITupleLambdas
{
    bool Fits(IFailureValue lambda, IMistType slot);
    int Compare(IFailureValue lambda, IMistType left, IMistType right);
}

internal static class TupleTargets
{
    public static IReadOnlyList<IMistType>? Slots(int arity, IMistType target, ITupleFacts facts)
    {
        if(facts.Normalized(target) is ITupleType tuple && tuple.ElementTypes.Count == arity)
        {
            foreach(var element in tuple.ElementTypes)
            {
                if(facts.IsSpread(element))
                {
                    return null;
                }
            }

            return tuple.ElementTypes;
        }

        return null;
    }

    public static bool HasSlots(int arity, IMistType target, ITupleFacts facts)
    {
        if(facts.Normalized(target) is IUnionType union)
        {
            foreach(var part in union.Constituents)
            {
                if(Slots(arity, part, facts) is not null)
                {
                    return true;
                }
            }

            return false;
        }

        return Slots(arity, target, facts) is not null;
    }

    public static IMistType? Target(IFailureValue literal, IMistType target, ITupleFacts facts, ITupleElementRule? rule, ITupleLambdas? lambdas)
    {
        if(facts.Normalized(target) is IUnionType union)
        {
            var candidates = new List<IMistType>();
            foreach(var part in union.Constituents)
            {
                if(FitsSlots(literal, part, facts, rule, lambdas))
                {
                    candidates.Add(part);
                }
            }

            return Chosen(literal, candidates, facts, lambdas);
        }

        if(FitsSlots(literal, target, facts, rule, lambdas))
        {
            return target;
        }

        return null;
    }

    private static IMistType? Chosen(IFailureValue literal, List<IMistType> candidates, ITupleFacts facts, ITupleLambdas? lambdas)
    {
        foreach(var part in candidates)
        {
            if(facts.Relations.IsIdentity(literal.Type, part))
            {
                return part;
            }
        }

        foreach(var part in candidates)
        {
            if(BeatsEach(literal, part, candidates, facts, lambdas))
            {
                return part;
            }
        }

        return null;
    }

    private static bool BeatsEach(IFailureValue literal, IMistType part, List<IMistType> candidates, ITupleFacts facts, ITupleLambdas? lambdas)
    {
        foreach(var other in candidates)
        {
            if(!ReferenceEquals(part, other) && Compare(literal, part, other, facts, lambdas) >= 0)
            {
                return false;
            }
        }

        return true;
    }

    public static int Compare(IFailureValue literal, IMistType left, IMistType right, ITupleFacts facts, ITupleLambdas? lambdas)
    {
        if(facts.Relations.IsIdentity(literal.Type, left) || facts.Relations.IsIdentity(literal.Type, right))
        {
            return ConversionOrder.Conversions(literal.Type, left, right, facts.Relations);
        }

        var elements = facts.ElementsOf(literal);
        if(Slots(elements.Count, left, facts) is IReadOnlyList<IMistType> first
            && Slots(elements.Count, right, facts) is IReadOnlyList<IMistType> second)
        {
            var better = 0;
            for(var i = 0; i < elements.Count; i++)
            {
                var comparison = CompareElement(elements[i], first[i], second[i], facts, lambdas);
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

        return ConversionOrder.Conversions(literal.Type, left, right, facts.Relations);
    }

    private static int CompareElement(IFailureValue element, IMistType left, IMistType right, ITupleFacts facts, ITupleLambdas? lambdas)
    {
        if(facts.IsTuple(element))
        {
            return Compare(element, left, right, facts, lambdas);
        }

        if(lambdas is ITupleLambdas trials && facts.IsLambda(element))
        {
            return trials.Compare(element, left, right);
        }

        var comparison = ConversionOrder.Conversions(element.Type, left, right, facts.Relations);
        if(comparison != 0 || (left is not ITypeParameter && right is not ITypeParameter))
        {
            return comparison;
        }

        return ConversionOrder.Prefer(facts.IsFree(left, right), facts.IsFree(right, left));
    }

    private static bool FitsSlots(IFailureValue literal, IMistType target, ITupleFacts facts, ITupleElementRule? rule, ITupleLambdas? lambdas)
    {
        var elements = facts.ElementsOf(literal);
        if(Slots(elements.Count, target, facts) is IReadOnlyList<IMistType> slots)
        {
            for(var i = 0; i < slots.Count; i++)
            {
                if(!FitsElement(elements[i], slots[i], facts, rule, lambdas))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    public static bool FitsElement(IFailureValue element, IMistType slot, ITupleFacts facts, ITupleElementRule? rule, ITupleLambdas? lambdas)
    {
        if(rule?.Decide(element, slot) is bool decided)
        {
            return decided;
        }

        var kind = facts.Classify(element.Type, slot);
        if(IsDirect(kind) || Is(kind, ElementConversion.Unclassified))
        {
            return true;
        }

        var expected = facts.Normalized(slot);
        return FitsRefinementBase(element, expected, facts)
            || (Is(kind, ElementConversion.None) && (FitsConstant(element, expected, facts)
                || (facts.IsTuple(element) && Target(element, expected, facts, rule, lambdas) is not null)));
    }

    private static bool IsDirect(ElementConversion kind)
    {
        return Is(kind, ElementConversion.Identity) || Is(kind, ElementConversion.Implicit);
    }

    private static bool Is(ElementConversion kind, ElementConversion expected)
    {
        return kind == expected;
    }

    public static IMistType? RefinementTarget(IFailureValue element, IMistType written, ITupleFacts facts)
    {
        var slot = facts.Normalized(written);
        if(FitsRefinementBase(element, slot, facts) && (slot is IUnionType || !facts.IsImplicit(element.Type, slot)))
        {
            return slot;
        }

        return null;
    }

    private static bool FitsRefinementBase(IFailureValue element, IMistType slot, ITupleFacts facts)
    {
        if(slot is IUnionType union)
        {
            foreach(var part in union.Constituents)
            {
                if(FitsRefinementBase(element, part, facts))
                {
                    return true;
                }
            }

            return false;
        }

        if(slot is IRefinedType refined)
        {
            return IsDirect(facts.Classify(element.Type, facts.Unrefined(refined))) || facts.ConstantFits(element, refined);
        }

        return false;
    }

    // A constant narrowing conversion cannot stand in for a separate proof of a refinement predicate.
    private static bool FitsConstant(IFailureValue element, IMistType slot, ITupleFacts facts)
    {
        if(slot is IRefinedType)
        {
            return false;
        }

        if(slot is IUnionType union)
        {
            foreach(var part in union.Constituents)
            {
                if(FitsConstant(element, part, facts))
                {
                    return true;
                }
            }

            return false;
        }

        return facts.ConstantFits(element, slot);
    }
}