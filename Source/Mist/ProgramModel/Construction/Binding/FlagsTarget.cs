using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Which flags enum an array literal builds a value of where a type is expected, or null where it is an array.
/// An array is preferred wherever the type could take one of any element, whether or not it could take this
/// literal's: such a literal already has a meaning, or an error of its own.
/// </summary>
internal static class FlagsTarget
{
    public static EnumType? Of(IMistType? expected, Func<IMistType, IMistType> arrayOf, TypeInterner interner)
    {
        if(expected is null)
        {
            return null;
        }

        if(Enum(expected, interner) is { } flags)
        {
            return flags;
        }

        return Plain(expected, interner) is UnionType union
            && union.Constituents.Select(member => Enum(member, interner)).OfType<EnumType>().ToList() is [var only]
            && !union.Constituents.Any(member => TakesArray(member, only, arrayOf, interner))
            ? only
            : null;
    }

    public static EnumType? Enum(IMistType type, TypeInterner interner)
    {
        return Plain(type, interner) is EnumType { IsFlags: true } flags ? flags : null;
    }

    public static bool TakesLiteral(IMistType type, Func<IMistType, IMistType> arrayOf, TypeInterner interner)
    {
        return Enum(type, interner) is not null || TakesArray(type, UnknownType.Instance, arrayOf, interner);
    }

    private static IMistType Plain(IMistType type, TypeInterner interner)
    {
        var plain = ConversionClassifier.Normalized(type, interner);

        return plain is RefinedType refined ? Plain(refined.BaseType, interner) : plain;
    }

    private static bool TakesArray(
        IMistType member, IMistType written, Func<IMistType, IMistType> arrayOf, TypeInterner interner, bool throughOperators = true)
    {
        var plain = Plain(member, interner);

        if(plain is EnumType)
        {
            return false;
        }

        if(plain is UnknownType or TypeParameter or AssociatedType or ErrorType or NotProjectedType)
        {
            return true;
        }

        var elements = plain is ConstructedType constructed ? constructed.TypeArguments.Append(written) : [written];

        return elements.Any(element => ConversionClassifier.IsImplicit(arrayOf(element), plain, interner))
            || (throughOperators && ConversionRelation.DeclaredOn(plain).Any(conversion =>
                conversion.Operator.IsImplicit && TakesArray(conversion.Parameter, written, arrayOf, interner, throughOperators: false)));
    }
}