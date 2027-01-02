using Mist.ProgramModel.Construction.Binding.Expressions;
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
        return CallForm.Close(
            candidate.ParametersList, substitution, arguments, interner,
            (argument, collection) => ArrayLiteralTargeting.TakesWhole(
                argument, collection, retypesArrays, () => ErasesLength(argument.Type, collection, interner), new ArrayLiteralFacts(interner)));
    }

    private static bool TakesElements(Expression argument, IMistType parameter, TypeInterner interner, bool retypesArrays)
    {
        return argument is ArrayLiteralExpression
            && ArrayLiteralTargeting.Takes(argument, parameter, retypesArrays, new ArrayLiteralFacts(interner));
    }
}