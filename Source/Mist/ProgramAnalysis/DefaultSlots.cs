using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class DefaultSlots
{
    public static IMistType ConcreteReceiver(IMistType receiver)
    {
        var seen = new HashSet<TypeParameter>();
        var current = Ancestry.Unwrap(OptionalUnion.InnerType(receiver) ?? receiver);

        while(current is TypeParameter parameter && seen.Add(parameter))
        {
            var bound = parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => Ancestry.Unwrap(constraint.ConstraintType))
                .FirstOrDefault(type => (type as ConstructedType)?.Definition is ConcreteType || type is ConcreteType or TypeParameter);

            if(bound is null)
            {
                break;
            }

            current = bound;
        }

        return current;
    }

    public static List<IMistType> Answering(CloneDerivation clones,
        IMistType concrete, object member, IMistType? selectedClosing = null, Func<Method, TypeSubstitution, bool>? admits = null)
    {
        return QualifiedAnswers.Call(clones, concrete, member, selectedClosing, admits: admits) is { Count: > 1 } answers
            ? answers.Select(answer => answer.Closing).ToList()
            : CompetingClosings(clones, concrete, member, selectedClosing, admits);
    }

    public static bool IsDecidedByConstraints(CloneDerivation clones, IMistType receiver, Method selected, IMistType closing)
    {
        return CompetingClosings(clones, receiver, selected, closing, (slot, _) => !OverloadSignature.Conditions(slot).Any()).Count
            < CompetingClosings(clones, receiver, selected, closing).Count;
    }

    public static List<IMistType> CompetingClosings(CloneDerivation clones,
        IMistType receiver, object? selected, IMistType? selectedClosing = null, Func<Method, TypeSubstitution, bool>? admits = null)
    {
        if(selected is not Method method || QualifiedAnswers.SlotOwner(method) is not { } owner
            || (method.SourceDeclaration ?? method) is not { Body: not null } slot)
        {
            return [];
        }

        var reached = QualifiedAnswers.Reached(receiver).ToList();
        var origins = reached.Where(each => ReferenceEquals(each.Abstract, owner)).ToList();

        if(reached.Count < 2 || origins.Count == 0)
        {
            return [];
        }

        var fillers = ConformanceAnalyzer.Fillers(receiver).ToList();
        var answers = new List<IMistType>();
        var selectedOrigin = origins.Find(each => selectedClosing is not null && ContextKeys.Same(each.Closing, selectedClosing));
        var signature = selectedOrigin.Substitution is { } chosen ? OverloadSignature.Of(slot, chosen, interner: null) : null;

        foreach(var (closing, abstractType, substitution, conformance) in reached)
        {
            var candidates = ReferenceEquals(abstractType, owner) ? [slot] : abstractType.MethodsList;

            if(candidates.Any(candidate => candidate is { Body: not null, Modifiers.IsStatic: false } && candidate.Name == slot.Name
                && (signature is null || signature == OverloadSignature.Of(candidate, substitution, interner: null))
                && (admits is null || admits(candidate, substitution))
                && (ReferenceEquals(candidate, slot) || origins.Exists(origin => SlotSignatures.Answers(clones, slot, candidate, origin.Substitution, substitution, interner: null)))
                && QualifiedAnswers.Method(clones, receiver, closing, candidate, substitution, interner: null) is null
                && ConformanceAnswers.Method(clones, candidate, substitution, fillers, conformance, interner: null) is null))
            {
                answers.Add(closing);
            }
        }

        return answers;
    }
}