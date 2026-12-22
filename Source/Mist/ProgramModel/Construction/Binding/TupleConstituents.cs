using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class TupleConstituents
{
    public static IReadOnlyList<ITupleType> Agreeing(UnionType union, IMistType tested)
    {
        if(tested is not ITupleType tuple || !HasDependentElements(tuple))
        {
            return [];
        }

        return [.. union.Constituents.OfType<ITupleType>().Where(constituent => Agrees(tuple, constituent))];
    }

    /// <summary>
    /// The tuple of a union that a tuple value enters where the two differ only in dependent slots: the one
    /// tuple of the value's arity, as <see cref="TupleLiteralSlots.Expected"/> picks it for a literal, each
    /// element differing from its own in nothing else. Stage 5 proves that each such slot fits and does not widen
    /// (runtime-dependent-values Requirements 2.1 and 2.8). A tuple met outside a union is left to the tuple conversion.
    /// </summary>
    public static ITupleType? Entered(UnionType union, IMistType value)
    {
        if(ConversionClassifier.Normalized(value, null) is not ITupleType tuple)
        {
            return null;
        }

        var tuples = union.Constituents.Select(constituent => ConversionClassifier.Normalized(constituent, null)).OfType<ITupleType>()
            .Where(constituent => constituent.ElementTypes.Count == tuple.ElementTypes.Count).ToList();

        return tuples is [var only] && Enters(tuple, only) ? only : null;
    }

    private static bool Enters(ITupleType value, ITupleType expected)
    {
        return value.ElementTypes.Count == expected.ElementTypes.Count && value.ElementTypes.Zip(expected.ElementTypes).All(pair =>
            (ConversionClassifier.Normalized(pair.First, null), ConversionClassifier.Normalized(pair.Second, null)) switch
            {
                (ITupleType inner, ITupleType outer) => Enters(inner, outer),
                var (element, met) => Same(element, met) || ConversionRelation.IsWithin(element, met)
                    || ConversionClassifier.AgreesUpToUnknownValues(element, met) || ConversionClassifier.AgreesUpToProof(element, met),
            });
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