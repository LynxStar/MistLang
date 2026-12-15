using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    /// <summary>
    /// The tiebreak between candidates no argument separates: A PARAMETER FIXED AT THE DECLARATION BEATS
    /// ONE THE RECEIVER'S TYPE ARGUMENT SUPPLIES. `this[int i]` takes an int in every instantiation,
    /// where `this[K key]` takes whatever that instantiation gives K, so at K = int the two coincide and
    /// the fixed one is the narrower intent. Fixed all the way down, so `Take(int[])` beats `Take(K[])`;
    /// and a candidate declaring no type parameters of its own is settled first, before the parameters
    /// are compared at all. Neither side is fixed in `Take(A)` beside `Take(B)`, nor in `Take(K, int)`
    /// beside `Take(int, K)`, which stay ambiguous.
    /// <para>
    /// ONLY ON IDENTICAL CLOSED PARAMETER TYPES, which is what keeps this a tiebreak rather than a second
    /// ranking: without that gate one position's genericity would settle a tie in another, and
    /// `Take(short, int)` would beat a generic `Take(uint, T)` for a byte argument, though
    /// method-overloading Requirement 3.3 gives a signed and an unsigned target no preference. Refusing
    /// the coinciding pair instead would leave neither callable, no cast telling them apart, since the
    /// cast's own type is what they already share.
    /// </para>
    /// </summary>
    private static bool BeatsOnSignature<T>(
        Applicant<T> left, Applicant<T> right, IReadOnlyList<Expression> arguments, TypeInterner interner)
        where T : class, IOverload
    {
        for(var i = 0; i < arguments.Count; i++)
        {
            if(!ConversionRelation.IsIdentity(ParameterType(left, i, arguments, interner), ParameterType(right, i, arguments, interner)))
            {
                return false;
            }
        }

        if((left.Method.TypeParametersList.Count > 0) == (right.Method.TypeParametersList.Count > 0)
            && CallForm.Prefer(left.Form, right.Form) is var form and not 0)
        {
            return form < 0;
        }

        if(MoreSpecificSignature(left.Method, right.Method, arguments.Count))
        {
            return true;
        }

        return PrefersFixedTypeArity(left.Method, right.Method, left.StatedTypeArity, arguments.Count);
    }

    internal static bool PrefersFixedTypeArity(IOverload left, IOverload right, int? statedTypeArity, int parameterCount)
    {
        return statedTypeArity is { } written
            && left.TypeParametersList.Count == written && right.TypeParametersList.Count != written
            && left.TypeParametersList.All(parameter => !parameter.IsPack)
            && !MoreSpecificSignature(right, left, parameterCount);
    }

    internal static bool MoreSpecificSignature(IOverload left, IOverload right, int count)
    {
        var leftIsGeneric = left.TypeParametersList.Count > 0;
        var rightIsGeneric = right.TypeParametersList.Count > 0;

        if(leftIsGeneric != rightIsGeneric)
        {
            return rightIsGeneric;
        }

        var moreSpecificSomewhere = false;

        for(var i = 0; i < count; i++)
        {
            var leftSlot = ValuePack.SlotOf(left.ParametersList, count, i);
            var rightSlot = ValuePack.SlotOf(right.ParametersList, count, i);
            var comparison = CompareSpecificity(left.ParametersList[leftSlot].Type, right.ParametersList[rightSlot].Type);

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

    private static int CompareSpecificity(IMistType left, IMistType right)
    {
        var leftIsOpen = left is ITypeParameter;
        var rightIsOpen = right is ITypeParameter;

        if(leftIsOpen != rightIsOpen)
        {
            return leftIsOpen ? 1 : -1;
        }

        if(leftIsOpen)
        {
            return 0;
        }

        if(left is IConstructedType leftConstructed
            && right is IConstructedType rightConstructed
            && ConversionRelation.IsIdentity(leftConstructed.Definition, rightConstructed.Definition))
        {
            return CompareParts(leftConstructed.TypeArguments, rightConstructed.TypeArguments);
        }

        if(left is ITupleType leftTuple && right is ITupleType rightTuple)
        {
            return CompareParts(leftTuple.ElementTypes, rightTuple.ElementTypes);
        }

        if(OptionalUnion.InnerType(left) is { } leftInner && OptionalUnion.InnerType(right) is { } rightInner)
        {
            return CompareSpecificity(leftInner, rightInner);
        }

        if(left is IFunctionType leftFunction && right is IFunctionType rightFunction)
        {
            return CompareParts(WithResult(leftFunction), WithResult(rightFunction));
        }

        return 0;
    }

    private static List<IMistType> WithResult(IFunctionType function)
    {
        var parts = new List<IMistType>(function.ParameterTypes) { function.ReturnType };

        return parts;
    }

    private static int CompareParts(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        if(left.Count != right.Count)
        {
            return 0;
        }

        var leftIsMoreSpecific = false;
        var rightIsMoreSpecific = false;

        for(var i = 0; i < left.Count; i++)
        {
            var comparison = CompareSpecificity(left[i], right[i]);
            leftIsMoreSpecific |= comparison < 0;
            rightIsMoreSpecific |= comparison > 0;
        }

        if(leftIsMoreSpecific == rightIsMoreSpecific)
        {
            return 0;
        }

        return leftIsMoreSpecific ? -1 : 1;
    }
}