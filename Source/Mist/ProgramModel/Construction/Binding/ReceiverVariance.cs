using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether C# is known to refuse a receiver as the type inference closed a block's receiver to. Inference reads a type
/// argument through its bases, where C# varies one only between references and only as its slot declares. Two types this
/// cannot judge are not refused, an optional and its present type among them: a type parameter's optional is spelled as
/// the parameter.
/// </summary>
internal static class ReceiverVariance
{
    public static bool Refuses(IMistType receiver, IMistType closed)
    {
        if(DelegateShape.Of(Present(receiver)) is { } function && DelegateShape.Of(Present(closed)) is { } target)
        {
            return RefusesFunction(function, target, isExact: false);
        }

        return Present(closed) is ConstructedType taken
            && TypeArgumentInference.Construction(Present(receiver), taken.Definition) is { } given
            && AnyArgumentRefused(given, taken, isExact: false);
    }

    private static bool RefusesFunction(IFunctionType given, IFunctionType taken, bool isExact)
    {
        return given.ParameterTypes.Count != taken.ParameterTypes.Count
            || RefusesArgument(given.ReturnType, taken.ReturnType, isExact)
            || taken.ParameterTypes.Zip(given.ParameterTypes).Any(pair => RefusesArgument(pair.First, pair.Second, isExact));
    }

    private static bool AnyArgumentRefused(ConstructedType given, ConstructedType taken, bool isExact)
    {
        return taken.Definition is MemberType definition
            && definition.TypeParametersList.Zip(given.TypeArguments, taken.TypeArguments).Any(slot =>
                slot.First.ClrDeclaresIn
                    ? RefusesArgument(slot.Third, slot.Second, isExact)
                    : RefusesArgument(slot.Second, slot.Third, isExact || !IsCovariant(definition, slot.First)));
    }

    private static bool RefusesArgument(IMistType from, IMistType to, bool isExact)
    {
        from = Present(from);
        to = Present(to);

        if(DelegateShape.Of(from) is { } given && DelegateShape.Of(to) is { } taken)
        {
            return RefusesFunction(given, taken, isExact);
        }

        if(from is ITupleType givenTuple && to is ITupleType takenTuple)
        {
            return givenTuple.ElementTypes.Count != takenTuple.ElementTypes.Count
                || givenTuple.ElementTypes.Zip(takenTuple.ElementTypes).Any(pair => RefusesArgument(pair.First, pair.Second, isExact: true));
        }

        if(Definition(from) is not { } source || Definition(to) is not { } target)
        {
            return false;
        }

        if(DistinctDeclarations.NamesOneType(source, target))
        {
            return from is ConstructedType held && to is ConstructedType slot && AnyArgumentRefused(held, slot, isExact);
        }

        if(isExact || source is StructType || target is StructType || Reached(to, source) is not null)
        {
            return true;
        }

        return Reached(from, target) is { } reached
            ? reached is ConstructedType above && to is ConstructedType below && AnyArgumentRefused(above, below, isExact)
            : target.Assembly.Kind is MistAssemblyKind.Self or MistAssemblyKind.Reference;
    }

    private static IMistType? Reached(IMistType from, MemberType definition)
    {
        return Definition(from) is { } own && DistinctDeclarations.NamesOneType(own, definition)
            ? from
            : ConversionRelation.Bases(from).Select(above => Reached(above, definition)).FirstOrDefault(above => above is not null);
    }

    private static bool IsCovariant(MemberType definition, TypeParameter parameter)
    {
        return parameter.ClrDeclaresOut || new[] { WellKnownTypes.IEnumerable, WellKnownTypes.IEnumerator, WellKnownTypes.Array, WellKnownTypes.ReadOnlySpan }
            .Any(known => known.FullyQualifiedName == definition.FullyQualifiedName);
    }

    private static IMistType Present(IMistType type)
    {
        var unrefined = ConversionRelation.Unrefined(type);
        return OptionalUnion.InnerType(unrefined) is { } inner ? ConversionRelation.Unrefined(inner) : unrefined;
    }

    private static MemberType? Definition(IMistType type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as MemberType;
    }
}