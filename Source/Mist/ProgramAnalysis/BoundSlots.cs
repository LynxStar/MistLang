using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The abstract bounds of a type parameter that answer one call on it alike. Lookup keeps one of several
/// slots with one open signature, so the call names a single slot however many bounds declare it. A slot an
/// inheriting abstract declares again is hidden, and a class bound that answers the call settles it.
/// </summary>
internal static class BoundSlots
{
    public static List<IMistType> CompetingBounds(IMistType receiver, object? selected)
    {
        if(Ancestry.Unwrap(OptionalUnion.InnerType(receiver) ?? receiver) is not TypeParameter parameter
            || selected is not Method method || QualifiedAnswers.SlotOwner(method) is null)
        {
            return [];
        }

        var slot = method.SourceDeclaration ?? method;
        var answers = Answers(parameter, slot);

        if(answers.Count < 2 || AnsweredByClass(receiver, slot.Name, answers))
        {
            return [];
        }

        var visible = answers.Where(answer => !answers.Exists(other => Hides(other, answer))).ToList();
        var tied = answers.Where(answer => ReferenceEquals(answer.Slot, slot))
            .Select(origin => visible.Where(answer => answer.Signature == origin.Signature).Select(answer => answer.Closing).ToList())
            .ToList();

        return tied.Count > 0 && tied.TrueForAll(closings => closings.Count > 1) ? tied[0] : [];
    }

    private static List<Answer> Answers(TypeParameter parameter, Method slot)
    {
        var answers = new List<Answer>();

        if(OverloadSignature.Of(slot, TypeSubstitution.Empty, interner: null) is not { } open)
        {
            return answers;
        }

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(Bounds(parameter, []), interner: null))
        {
            var candidate = definition.MethodsList.Find(each => !each.Modifiers.IsStatic && each.Name == slot.Name
                && OverloadSignature.Of(each, TypeSubstitution.Empty, interner: null) == open);

            if(candidate is not null && !answers.Exists(answer => ContextKeys.Same(answer.Closing, closing))
                && OverloadSignature.Of(candidate, substitution, interner: null) is { } signature)
            {
                answers.Add(new Answer(closing, candidate, signature));
            }
        }

        return answers;
    }

    private static IEnumerable<IMistType> Bounds(TypeParameter parameter, HashSet<TypeParameter> seen)
    {
        return !seen.Add(parameter) ? [] : parameter.ConstraintsList.OfType<TypeConstraint>()
            .Select(constraint => Ancestry.Unwrap(constraint.ConstraintType))
            .SelectMany(bound => bound is TypeParameter forwarded ? Bounds(forwarded, seen) : [bound]);
    }

    private static bool AnsweredByClass(IMistType receiver, string name, List<Answer> answers)
    {
        var concrete = DefaultSlots.ConcreteReceiver(receiver);

        return ConformanceAnalyzer.Fillers(concrete).Any(filler => filler.Method is { } member && member.Name == name
                && answers.Exists(answer => answer.Signature == OverloadSignature.Of(member, filler.Substitution, interner: null)))
            || QualifiedAnswers.Reached(concrete).Any(reached => answers.Exists(answer => ContextKeys.Same(answer.Closing, reached.Closing)));
    }

    private static bool Hides(Answer nearer, Answer inherited)
    {
        return !ReferenceEquals(nearer, inherited) && nearer.Signature == inherited.Signature
            && AbstractInheritance.Reached([nearer.Closing], interner: null).Skip(1).Any(reached => ContextKeys.Same(reached.Type, inherited.Closing));
    }

    private sealed record Answer(IMistType Closing, Method Slot, string Signature);
}