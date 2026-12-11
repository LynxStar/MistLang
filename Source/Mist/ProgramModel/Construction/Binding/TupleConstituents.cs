using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleConstituents
{
    public static IMistType? Agreeing(UnionType union, IMistType tested)
    {
        if(tested is not ITupleType tuple || !HasDependentElements(tuple))
        {
            return null;
        }

        return union.Constituents.FirstOrDefault(held => held is ITupleType constituent && Agrees(tuple, constituent));
    }

    public static bool TestsSlots(IMistType tested, IMistType constituent)
    {
        return tested is ITupleType tuple && constituent is ITupleType held && HasDependentElements(tuple) && Agrees(tuple, held);
    }

    private static bool HasDependentElements(ITupleType tuple)
    {
        return tuple.ElementTypes.Any(element => element switch
        {
            ITupleType nested => HasDependentElements(nested),
            ConstructedType { Definition: IHasTypeParameters declared } => declared.TypeParametersList.Exists(slot => slot is { IsDependent: true, IsPack: false }),
            _ => false,
        });
    }

    private static bool Agrees(IMistType tested, IMistType held)
    {
        if(tested is ITupleType tuple && held is ITupleType constituent)
        {
            return tuple.ElementTypes.Count == constituent.ElementTypes.Count
                && tuple.ElementTypes.Zip(constituent.ElementTypes).All(pair => Agrees(pair.First, pair.Second));
        }

        if(Same(tested, held))
        {
            return true;
        }

        if(tested is not ConstructedType asked || held is not ConstructedType source
            || !Same(asked.Definition, source.Definition)
            || !Same(asked.Enclosing, source.Enclosing)
            || asked.TypeArguments.Count != source.TypeArguments.Count)
        {
            return false;
        }

        return asked.TypeArguments.Zip(source.TypeArguments).Select((arguments, i) => (arguments.First, arguments.Second, Ordinal: i))
            .All(pair => Same(pair.First, pair.Second)
                || ConversionClassifier.OwesProof(pair.First, pair.Second, asked.Definition, pair.Ordinal)
                || ConversionClassifier.OwesProof(pair.Second, pair.First, asked.Definition, pair.Ordinal)
                || (asked.Definition is AbstractType && pair.First is LiftedType && pair.Second is LiftedType));
    }

    private static bool Same(IMistType? left, IMistType? right)
    {
        return ReferenceEquals(left, right) || (left is not null && right is not null && ConversionRelation.IsIdentity(left, right));
    }
}