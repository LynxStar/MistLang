using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ISlotValues
{
    bool Meets(ISlotValues other);
}

internal interface IAsConversionFacts : IValueSlots
{
    bool IsIdentity(IMistType source, IMistType target);
    bool IsWithinAsItself(IMistType source, IMistType target);
    bool IsHeldAsItself(IMistType source, IMistType target);
    bool IsOptional(IUnionType union);
    IMistType? MatchConstituent(IUnionType union, IMistType target);
    bool RequiresErasedQualification(IMistType source, IMistType target);
    bool IsUnknown(IMistType subject);
    bool IsRefinement(IMistType argument);
    object? LiftedValue(IMistType argument);
    ISlotValues? ValuesOf(IMistType argument);
}

internal readonly struct AsClassification
{
    public AsConversionKind? Kind { get; }
    public IMistType? Constituent { get; }

    public AsClassification(AsConversionKind? kind, IMistType? constituent)
    {
        Kind = kind;
        Constituent = constituent;
    }
}

internal static class AsConversions
{
    public static AsClassification Classify(IMistType source, IMistType target, IAsConversionFacts facts)
    {
        if(facts.IsIdentity(source, target))
        {
            return new AsClassification(AsConversionKind.Identity, null);
        }

        if(facts.IsWithinAsItself(source, target))
        {
            return new AsClassification(AsConversionKind.Widening, null);
        }

        if(source is IUnionType union && !facts.IsOptional(union) && HoldingConstituent(union, target, facts) is IMistType constituent)
        {
            return new AsClassification(AsConversionKind.UnionExtraction, constituent);
        }

        if(!facts.RequiresErasedQualification(source, target)
            && (facts.IsUnknown(source) || facts.IsHeldAsItself(target, source) || TestsClosing(source, target, facts)))
        {
            return new AsClassification(AsConversionKind.Narrowing, null);
        }

        return new AsClassification(null, null);
    }

    private static IMistType? HoldingConstituent(IUnionType union, IMistType target, IAsConversionFacts facts)
    {
        var matched = facts.MatchConstituent(union, target);
        if(matched is IMistType reached && facts.IsWithinAsItself(target, reached) && !facts.IsHeldAsItself(target, reached))
        {
            foreach(var constituent in union.Constituents)
            {
                if(facts.IsHeldAsItself(target, constituent))
                {
                    return constituent;
                }
            }

            return null;
        }

        return matched;
    }

    private static bool TestsClosing(IMistType source, IMistType target, IAsConversionFacts facts)
    {
        if(source is IConstructedType held && held.Definition is IMemberType declaration && target is IConstructedType tested
            && ReferenceEquals(declaration, tested.Definition) && SameEnclosing(held.Enclosing, tested.Enclosing, facts)
            && HoldsRefinement(held, facts) && held.TypeArguments.Count == tested.TypeArguments.Count
            && held.TypeArguments.Count == declaration.TypeParameters.Count)
        {
            foreach(var parameter in declaration.TypeParameters)
            {
                if(!SlotMayMatch(declaration, parameter, held.TypeArguments[parameter.Ordinal], tested.TypeArguments[parameter.Ordinal], facts))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool SameEnclosing(IConstructedType? held, IConstructedType? tested, IAsConversionFacts facts)
    {
        if(held is IConstructedType outer && tested is IConstructedType other)
        {
            return ReferenceEquals(outer, other) || facts.IsIdentity(outer, other);
        }

        return held is null && tested is null;
    }

    private static bool HoldsRefinement(IConstructedType held, IAsConversionFacts facts)
    {
        foreach(var argument in held.TypeArguments)
        {
            if(facts.IsRefinement(argument))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SlotMayMatch(
        IMemberType declaration, ITypeParameter parameter, IMistType held, IMistType tested, IAsConversionFacts facts)
    {
        if(RefinementDomains.HoldsOneValue(parameter, facts))
        {
            return declaration is IAbstractType || !Disjoint(held, tested, facts);
        }

        return ReferenceEquals(held, tested) || facts.IsIdentity(held, tested);
    }

    private static bool Disjoint(IMistType held, IMistType tested, IAsConversionFacts facts)
    {
        var left = facts.LiftedValue(held);
        var right = facts.LiftedValue(tested);
        if(left is not null && right is not null)
        {
            return !Equals(left, right);
        }

        if(facts.ValuesOf(held) is ISlotValues values && facts.ValuesOf(tested) is ISlotValues other)
        {
            return !values.Meets(other);
        }

        return false;
    }
}