using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TypePairs
{
    public static bool Construction(ConstructedType left, ConstructedType right, Func<IMistType, IMistType, bool> same,
        Func<ConstructedType?, bool>? missingOwner = null, bool ownerFirst = false)
    {
        var first = TypeParts.Construction(left);
        var second = TypeParts.Construction(right);
        return ownerFirst ? ownersMatch() && argumentsMatch() : argumentsMatch() && ownersMatch();

        bool argumentsMatch()
        {
            return InOrder(first.Arguments.Items, second.Arguments.Items, same);
        }

        bool ownersMatch()
        {
            if(first.Enclosing is { } a && second.Enclosing is { } b)
            {
                return same(a, b);
            }

            var owner = first.Enclosing ?? second.Enclosing;
            return owner is null || missingOwner?.Invoke(owner) == true;
        }
    }

    public static bool Tuple(ITupleType left, ITupleType right, Func<IMistType, IMistType, bool> same)
    {
        return InOrder(TypeParts.Elements(left).Items, TypeParts.Elements(right).Items, same);
    }

    public static bool Pack(TypePackValue left, TypePackValue right, Func<IMistType, IMistType, bool> same)
    {
        return InOrder(TypeParts.Elements(left).Items, TypeParts.Elements(right).Items, same);
    }

    public static bool Signature(IFunctionType left, IFunctionType right, Func<IMistType, IMistType, bool> same, bool inputsFirst = false)
    {
        var first = TypeParts.Signature(left);
        var second = TypeParts.Signature(right);
        return inputsFirst ? inputsMatch() && resultsMatch() : resultsMatch() && inputsMatch();

        bool inputsMatch()
        {
            return InOrder(first.Inputs.Items, second.Inputs.Items, same);
        }

        bool resultsMatch()
        {
            return same(first.Result.Type, second.Result.Type);
        }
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
        var first = TypeParts.Constituents(left).Items;
        var second = TypeParts.Constituents(right).Items;
        return first.Count == second.Count && CoveredBy(first, second, same) && CoveredBy(second, first, same, reverse: true);
    }

    public static bool CoveredBy(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, Func<IMistType, IMistType, bool> same,
        bool reverse = false)
    {
        return left.All(item => right.Any(other => reverse ? same(other, item) : same(item, other)));
    }
}