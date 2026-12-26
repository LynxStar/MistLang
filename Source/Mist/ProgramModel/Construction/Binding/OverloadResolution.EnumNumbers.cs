using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    internal static IMistType? EnumNumber(IMistType argument, TypeInterner interner)
    {
        return ConversionClassifier.Normalized(ConversionRelation.Unrefined(argument), interner) is var type && EnumClosings.CopySource(type) is { } source
            ? EnumNumber(source, interner)
            : EnumClosings.Underlying(type);
    }

    private static bool TakesEnumNumber(IMistType argument, IMistType parameter, TypeInterner interner)
    {
        return EnumNumber(argument, interner) is not null
            && ConversionClassifier.Classify(argument, ConversionRelation.Unrefined(parameter), interner) == ConversionKind.Implicit;
    }

    private static int CompareEnumNumbers(IMistType argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var isExact = ConversionRelation.IsIdentity(argument, left) || ConversionRelation.IsIdentity(argument, right);
        return CompareConversions(isExact ? argument : EnumNumber(argument, interner) ?? argument, left, right);
    }
}