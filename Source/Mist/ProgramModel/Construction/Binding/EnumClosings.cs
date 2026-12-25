using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// An enum nested in a generic is one type for each closing of that generic, and each is a <see cref="ConstructedType"/>
/// of the one declaration. A rule about enums has to ask here, since a test for <see cref="EnumType"/> sees only the open one.
/// A projected enum answers for itself alone: the CLR decides what a closed one of those admits.
/// </summary>
internal static class EnumClosings
{
    public static EnumType? Declared(IMistType? type)
    {
        return type as EnumType ?? (type is ConstructedType { Definition: EnumType { Assembly.HasMistSource: true } nested } ? nested : null);
    }

    public static IMistType? Underlying(IMistType? type)
    {
        return Declared(type) is { } declaration && (declaration.Packing is null || declaration.HasFlagBacking)
            && declaration.UnderlyingType is { } underlying
            ? TypeSubstitution.ForReceiver(type as ConstructedType).Apply(underlying, interner: null)
            : null;
    }

    public static bool IsStoredInPlace(IMistType argument)
    {
        var present = ConversionRelation.Unrefined(argument);
        return Declared(OptionalUnion.InnerType(present) is { } inner ? ConversionRelation.Unrefined(inner) : present) is { Assembly.HasMistSource: true };
    }
}