using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

public interface IRankedSignature
{
    int TypeParameterCount { get; }
    bool HasPack { get; }
    IMistType ParameterType(int argumentCount, int index);
}

public static class SignatureOrder
{
    public static bool PrefersFixedTypeArity(
        IRankedSignature left, IRankedSignature right, int? statedTypeArity, int argumentCount, IRankingRelations relations)
    {
        if(statedTypeArity is int written)
        {
            return left.TypeParameterCount == written && right.TypeParameterCount != written
                && !left.HasPack
                && !IsMoreSpecific(right, left, argumentCount, relations);
        }

        return false;
    }

    public static bool IsMoreSpecific(IRankedSignature left, IRankedSignature right, int argumentCount, IRankingRelations relations)
    {
        var rightIsGeneric = right.TypeParameterCount > 0;
        if((left.TypeParameterCount > 0) != rightIsGeneric)
        {
            return rightIsGeneric;
        }

        var moreSpecificSomewhere = false;
        for(var i = 0; i < argumentCount; i++)
        {
            var comparison = Compare(left.ParameterType(argumentCount, i), right.ParameterType(argumentCount, i), relations);
            if(comparison > 0)
            {
                return false;
            }

            if(comparison < 0)
            {
                moreSpecificSomewhere = true;
            }
        }

        return moreSpecificSomewhere;
    }

    private static int Compare(IMistType left, IMistType right, IRankingRelations relations)
    {
        var leftIsOpen = left is ITypeParameter;
        var rightIsOpen = right is ITypeParameter;
        if(leftIsOpen || rightIsOpen)
        {
            return ConversionOrder.Prefer(rightIsOpen, leftIsOpen);
        }

        if(left is IConstructedType leftConstructed && right is IConstructedType rightConstructed
            && relations.IsIdentity(leftConstructed.Definition, rightConstructed.Definition))
        {
            return CompareParts(leftConstructed.TypeArguments, rightConstructed.TypeArguments, relations);
        }

        if(left is ITupleType leftTuple && right is ITupleType rightTuple)
        {
            return CompareParts(leftTuple.ElementTypes, rightTuple.ElementTypes, relations);
        }

        if(relations.OptionalInner(left) is IMistType leftInner && relations.OptionalInner(right) is IMistType rightInner)
        {
            return Compare(leftInner, rightInner, relations);
        }

        if(left is IFunctionType leftFunction && right is IFunctionType rightFunction)
        {
            return CompareParts(WithResult(leftFunction), WithResult(rightFunction), relations);
        }

        return 0;
    }

    private static IReadOnlyList<IMistType> WithResult(IFunctionType function)
    {
        var parts = new List<IMistType>();
        parts.AddRange(function.ParameterTypes);
        parts.Add(function.ReturnType);
        return parts;
    }

    private static int CompareParts(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, IRankingRelations relations)
    {
        if(left.Count != right.Count)
        {
            return 0;
        }

        var leftIsMoreSpecific = false;
        var rightIsMoreSpecific = false;
        for(var i = 0; i < left.Count; i++)
        {
            var comparison = Compare(left[i], right[i], relations);
            leftIsMoreSpecific |= comparison < 0;
            rightIsMoreSpecific |= comparison > 0;
        }

        return ConversionOrder.Prefer(leftIsMoreSpecific, rightIsMoreSpecific);
    }
}