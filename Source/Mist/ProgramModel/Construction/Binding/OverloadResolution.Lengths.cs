using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    private static Applicant<T> ErasingLengths<T>(Applicant<T> candidate, IReadOnlyList<Expression> arguments, TypeInterner interner)
        where T : class, IOverload
    {
        var facts = new LengthBindingFacts(interner, arguments);
        var erasing = candidate with
        {
            Form = CallForm.Close(candidate.Method.ParametersList, candidate.Substitution, arguments, interner,
                (argument, collection) => LengthErasure.Erases(argument.Type, collection, facts)),
            ErasesLengths = true,
        };

        return LengthErasure.NeedsRetry(erasing, facts, facts) ? erasing : candidate;
    }

    private static bool DropsKeptLength<T>(
        Applicant<T> candidate, List<Applicant<T>> applicable, IReadOnlyList<Expression> arguments, TypeInterner interner)
        where T : class, IOverload
    {
        var facts = new LengthBindingFacts(interner, arguments);
        return LengthErasure.DropsKeptLength(candidate, applicable, facts, facts);
    }

    private static bool HasLength(IMistType argument, TypeInterner interner)
    {
        return LengthErasure.HasLength(argument, new LengthBindingFacts(interner));
    }

    private static bool ErasesLength(IMistType argument, IMistType parameter, TypeInterner interner)
    {
        return LengthErasure.Erases(argument, parameter, new LengthBindingFacts(interner));
    }
}