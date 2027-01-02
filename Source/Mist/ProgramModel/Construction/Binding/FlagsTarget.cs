using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class FlagsTarget
{
    public static EnumType? Of(IMistType? expected, Func<IMistType, IMistType> arrayOf, TypeInterner interner)
    {
        return (EnumType?)FlagTargets.Of(expected, arrayOf, new Facts(interner));
    }

    public static EnumType? Enum(IMistType type, TypeInterner interner)
    {
        return (EnumType?)FlagTargets.Enum(type, new Facts(interner));
    }

    public static bool TakesLiteral(IMistType type, Func<IMistType, IMistType> arrayOf, TypeInterner interner)
    {
        return FlagTargets.TakesLiteral(type, UnknownType.Instance, arrayOf, new Facts(interner));
    }

    private sealed class Facts(TypeInterner interner) : IFlagTypeFacts
    {
        public IMistType Normalize(IMistType entity)
        {
            return ConversionClassifier.Normalized(entity, interner);
        }

        public bool IsUnresolved(IMistType entity)
        {
            return entity is UnknownType or ErrorType or NotProjectedType;
        }

        public bool Converts(IMistType source, IMistType target)
        {
            return ConversionClassifier.IsImplicit(source, target, interner);
        }

        public bool AnyImplicitParameter(IMistType owner, Func<IMistType, bool> accepts)
        {
            return ConversionRelation.DeclaredOn(owner).Any(conversion => conversion.Operator.IsImplicit && accepts(conversion.Parameter));
        }
    }
}