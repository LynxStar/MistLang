using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IRankingRelations
{
    bool IsIdentity(IMistType left, IMistType right);
    bool IsNarrower(IMistType source, IMistType target);
    bool AgreesUpToUnknownValues(IMistType source, IMistType target);
    bool IsVoid(IMistType result);
    IMistType? ArrayElement(IMistType array);
    IMistType? OptionalInner(IMistType written);
}

public static class ConversionOrder
{
    public static int Conversions(IMistType argument, IMistType left, IMistType right, IRankingRelations relations)
    {
        if(relations.IsIdentity(left, right))
        {
            return 0;
        }

        var leftIsExact = relations.IsIdentity(argument, left);
        var rightIsExact = relations.IsIdentity(argument, right);
        if(leftIsExact != rightIsExact)
        {
            return Prefer(leftIsExact, rightIsExact);
        }

        return Prefer(relations.IsNarrower(left, right), relations.IsNarrower(right, left));
    }

    public static int Targets(IMistType left, IMistType right, IRankingRelations relations)
    {
        return Prefer(Reaches(left, right, relations), Reaches(right, left, relations));
    }

    public static int Erasures(IMistType argument, IMistType left, IMistType right, IRankingRelations relations)
    {
        var leftOnlyErases = relations.AgreesUpToUnknownValues(argument, left);
        var rightOnlyErases = relations.AgreesUpToUnknownValues(argument, right);
        if(leftOnlyErases != rightOnlyErases)
        {
            return Prefer(leftOnlyErases, rightOnlyErases);
        }

        return Prefer(relations.AgreesUpToUnknownValues(left, right), relations.AgreesUpToUnknownValues(right, left));
    }

    internal static int Prefer(bool left, bool right)
    {
        if(left == right)
        {
            return 0;
        }

        return left ? -1 : 1;
    }

    private static bool Reaches(IMistType from, IMistType to, IRankingRelations relations)
    {
        if(relations.IsNarrower(from, to))
        {
            return true;
        }

        if(relations.ArrayElement(from) is IMistType source && relations.ArrayElement(to) is IMistType target
            && Reaches(source, target, relations))
        {
            return true;
        }

        if(from is ITupleType tuple && to is ITupleType other)
        {
            return EachReaches(tuple.ElementTypes, other.ElementTypes, relations);
        }

        if(from is IFunctionType function && to is IFunctionType slot)
        {
            return EachIsIdentical(function.ParameterTypes, slot.ParameterTypes, relations)
                && (relations.IsVoid(slot.ReturnType) || Reaches(function.ReturnType, slot.ReturnType, relations));
        }

        return false;
    }

    private static bool EachReaches(IReadOnlyList<IMistType> from, IReadOnlyList<IMistType> to, IRankingRelations relations)
    {
        if(from.Count != to.Count)
        {
            return false;
        }

        for(var i = 0; i < from.Count; i++)
        {
            if(!Reaches(from[i], to[i], relations))
            {
                return false;
            }
        }

        return true;
    }

    private static bool EachIsIdentical(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, IRankingRelations relations)
    {
        if(left.Count != right.Count)
        {
            return false;
        }

        for(var i = 0; i < left.Count; i++)
        {
            if(!relations.IsIdentity(left[i], right[i]))
            {
                return false;
            }
        }

        return true;
    }
}