using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    private static CallForm FormOf<T>(
        T candidate, TypeSubstitution substitution, IReadOnlyList<Expression> arguments, TypeInterner interner, bool retypesArrays)
        where T : class, IOverload
    {
        return CallForm.Of(
            ValuePack.Expand(candidate.ParametersList, substitution, interner), arguments,
            (argument, collection) => TakesElements(argument, collection, interner, retypesArrays)
                || (retypesArrays && ErasesLength(argument.Type, collection, interner)));
    }

    private static bool TakesElements(Expression argument, IMistType parameter, TypeInterner interner, bool retypesArrays)
    {
        return argument is ArrayLiteralExpression literal
            && (retypesArrays || literal.HasNoCommonType)
            && ArrayLiteralConversion.Fits(literal, parameter, interner);
    }
}