using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public static class TypePairing
{
    public static bool Construction(IConstructedType left, IConstructedType right, Func<IMistType, IMistType, bool> same,
        Func<IConstructedType, bool>? missingOwner, bool ownerFirst)
    {
        var first = left.TypeArguments;
        var a = left.Enclosing;
        var second = right.TypeArguments;
        var b = right.Enclosing;
        if(ownerFirst)
        {
            return Owners(a, b, same, missingOwner) && InOrder(first, second, same);
        }

        return InOrder(first, second, same) && Owners(a, b, same, missingOwner);
    }

    private static bool Owners(IConstructedType? left, IConstructedType? right, Func<IMistType, IMistType, bool> same,
        Func<IConstructedType, bool>? missingOwner)
    {
        if(left is IConstructedType first)
        {
            if(right is IConstructedType second)
            {
                return same(first, second);
            }

            return missingOwner is Func<IConstructedType, bool> accept && accept(first);
        }

        if(right is IConstructedType owner)
        {
            return missingOwner is Func<IConstructedType, bool> accept && accept(owner);
        }

        return true;
    }

    public static bool Tuple(ITupleType left, ITupleType right, Func<IMistType, IMistType, bool> same)
    {
        return InOrder(left.ElementTypes, right.ElementTypes, same);
    }

    public static bool Pack(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same)
    {
        return InOrder(left, right, same);
    }

    public static bool Signature(IFunctionType left, IFunctionType right, Func<IMistType, IMistType, bool> same, bool inputsFirst)
    {
        var first = left.ParameterTypes;
        var a = left.ReturnType;
        var second = right.ParameterTypes;
        var b = right.ReturnType;
        if(inputsFirst)
        {
            return InOrder(first, second, same) && same(a, b);
        }

        return same(a, b) && InOrder(first, second, same);
    }

    public static bool InOrder(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same)
    {
        if(left.Count != right.Count)
        {
            return false;
        }

        for(var i = 0; i < left.Count; i++)
        {
            if(!same(left[i], right[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static bool SameConstituents(IUnionType left, IUnionType right, Func<IMistType, IMistType, bool> same)
    {
        var first = left.Constituents;
        var second = right.Constituents;
        return first.Count == second.Count && CoveredBy(first, second, same, false) && CoveredBy(second, first, same, true);
    }

    public static bool CoveredBy(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same,
        bool reverse)
    {
        for(var i = 0; i < left.Count; i++)
        {
            var item = left[i];
            var found = false;
            for(var j = 0; j < right.Count; j++)
            {
                var other = right[j];
                if((reverse && same(other, item)) || (!reverse && same(item, other)))
                {
                    found = true;
                    break;
                }
            }

            if(!found)
            {
                return false;
            }
        }

        return true;
    }
}