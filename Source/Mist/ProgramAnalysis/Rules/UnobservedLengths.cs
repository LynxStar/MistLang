using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class UnobservedLengths
{
    internal static IMistType? Find(IMistType tested, IMistType source)
    {
        var target = Requirement.Unrefined(tested);
        var held = Requirement.Unrefined(source);
        if(held is UnionType union)
        {
            return union.Constituents.Where(part => !OptionalUnion.IsVoid(part))
                .Select(part => Find(target, part)).FirstOrDefault(found => found is not null);
        }

        switch(target)
        {
            case ConstructedType { TypeArguments: [var element, _] } sequence when WellKnownTypes.HasErasedLength(sequence.Definition):
                if(RequiresLength(element))
                {
                    return sequence;
                }

                return Find(element, held is ConstructedType known && WellKnownTypes.HasErasedLength(known.Definition)
                    ? known.TypeArguments[0] : UnknownType.Instance);

            case ConstructedType container when container.TypeArguments.Any(CarriesLength):
                return CanHideLength(held, container) ? container : null;

            case ITupleType tuple:
                var elements = held is ITupleType input ? input.ElementTypes : [];
                return tuple.ElementTypes.Select((part, i) => Find(part, elements.ElementAtOrDefault(i) ?? UnknownType.Instance))
                    .FirstOrDefault(found => found is not null);

            case UnionType optional when OptionalUnion.InnerType(optional) is { } inner:
                return Find(inner, held);

            default:
                return null;
        }
    }

    private static bool RequiresLength(IMistType type)
    {
        return Requirement.Unrefined(type) switch
        {
            ConstructedType { TypeArguments: [_, LiftedType or CapturedValue or RefinementArgument or TypeParameter { IsDependent: true }] } sequence
                => WellKnownTypes.HasErasedLength(sequence.Definition),
            ITupleType tuple => tuple.ElementTypes.Any(RequiresLength),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => RequiresLength(inner),
            _ => false,
        };
    }

    private static bool CarriesLength(IMistType type)
    {
        return RequiresLength(type) || CastAnalyzer.Nested(type).Any(CarriesLength);
    }

    private static bool CanHideLength(IMistType held, ConstructedType target)
    {
        if(SlotReads.Closing(held, target.Definition) is { } projected)
        {
            return Ambiguous(projected, target);
        }

        if(held is ConstructedType known && SlotReads.Closing(target, known.Definition) is { } ancestor
            && target.Definition is IHasTypeParameters generic)
        {
            if(!EmittedType.IsSame(known, ancestor, null))
            {
                return false;
            }

            // Only arguments carried into the base can be established by a value of the base type.
            var open = new ConstructedType(target.Definition, generic.TypeParametersList);
            var carried = SlotReads.Closing(open, known.Definition);
            return carried is null || !TypeIdentity.Same(known, ancestor)
                || generic.TypeParametersList.Zip(target.TypeArguments)
                    .Any(pair => CarriesLength(pair.Second) && !CastAnalyzer.TypeParameters(carried).Contains(pair.First));
        }

        return PatternAnalyzer.CanMatch(held, target, null);
    }

    private static bool Ambiguous(ConstructedType held, ConstructedType target)
    {
        return !TypeIdentity.Same(held, target) && EmittedType.IsSame(held, target, null);
    }
}