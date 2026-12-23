using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class UnsizedArray
{
    public static IMistType? Of(IMistType type, TypeInterner interner)
    {
        var sized = ConversionClassifier.Normalized(ConversionRelation.Unrefined(type), interner);

        if(OptionalUnion.InnerType(sized) is { } inner)
        {
            return Of(inner, interner) is { } unsized
                ? interner.GetOrCreateUnionType([unsized, .. ((UnionType)sized).Constituents.Where(OptionalUnion.IsVoid)])
                : null;
        }

        return sized is ConstructedType { TypeArguments: [var element, var length] } array
            && WellKnownTypes.HasErasedLength(array.Definition)
            && length is not (UnknownType or UnknownValueType)
            && array.Definition is IHasTypeParameters { TypeParametersList: [_, { Domain: { } domain }] }
            ? interner.GetOrCreateConstructedType(array.Definition, [element, interner.GetOrCreateUnknownValue(domain)])
            : null;
    }

    public static bool IsWithin(IMistType from, IMistType to, TypeInterner interner)
    {
        return ConversionRelation.IsWithin(from, to)
            || (Of(from, interner) is { } unsized && ConversionRelation.IsWithin(unsized, to));
    }
}