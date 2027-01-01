using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The abstracts that answer one call alike, on a type parameter through its bounds or on a value held as an abstract
/// through those it inherits. The bound call names a single slot
/// however many bounds declare it: lookup keeps one of several slots with one open signature, and overload
/// resolution binds the first of a tie whose signatures read the same, as those of two generic abstracts do.
/// Slots are therefore compared closed, at the closing the call's path reaches. A slot an inheriting abstract
/// declares again is hidden, a class bound that answers the call settles it, and a slot whose constraints the
/// call does not meet, that the arguments cannot take in the same form, or that method-overloading
/// Requirement 3.8 ranks apart, is no rival.
/// </summary>
internal static class BoundSlots
{
    public static List<IMistType> CompetingBounds(CloneDerivation clones,
        IMistType receiver, object? selected, IReadOnlyList<ConstructedType>? path = null, IReadOnlyList<Expression>? arguments = null,
        IReadOnlyList<IMistType>? typeArguments = null, TypeInterner? interner = null)
    {
        var held = Ancestry.Unwrap(OptionalUnion.InnerType(receiver) ?? receiver);

        if(held is not (TypeParameter or AbstractType or ConstructedType { Definition: AbstractType })
            || selected is not Method method || QualifiedAnswers.SlotOwner(method) is not { } owner)
        {
            return [];
        }

        var slot = method.SourceDeclaration ?? method;
        var answers = Answers(clones, held, slot.Name, typeArguments ?? [], interner ?? new());
        var origins = answers.FindAll(answer => ReferenceEquals(answer.Slot, slot));
        var reached = path is { Count: > 0 } && ReferenceEquals(path[^1].Definition, owner)
            ? TypeSubstitution.ForPath(null, path, interner: null).Apply(path[^1], interner: null)
            : owner;

        if(origins.Find(origin => ContextKeys.Same(origin.Closing, reached)) is { } chosen)
        {
            origins = [chosen];
        }

        var tied = origins.ConvertAll(origin => Tied(receiver, origin, answers, arguments));

        return tied.Count > 0 && tied.TrueForAll(closings => closings.Count > 1) ? tied[0] : [];
    }

    private static List<IMistType> Tied(IMistType receiver, Answer origin, List<Answer> answers, IReadOnlyList<Expression>? arguments)
    {
        var alike = answers.FindAll(answer => answer.Signature == origin.Signature);

        if(alike.Count < 2 || AnsweredByClass(receiver, origin.Slot.Name, alike))
        {
            return [];
        }

        var closings = new List<IMistType>();

        foreach(var answer in alike.Where(answer => !alike.Exists(other => Hides(other, answer)) && Rivals(origin, answer, arguments)))
        {
            if(!closings.Exists(closing => ContextKeys.Same(closing, answer.Closing)))
            {
                closings.Add(answer.Closing);
            }
        }

        return closings;
    }

    /// <summary>
    /// The slots a call would share its name and signature with if only the constraints <paramref name="reads"/> keeps
    /// decided what it meets.
    /// </summary>
    public static IEnumerable<Method> Rechosen(CloneDerivation clones,
        IMistType receiver, Method selected, IReadOnlyList<IMistType> typeArguments, TypeInterner interner, Func<TypeParameterConstraint, bool> reads)
    {
        var held = Ancestry.Unwrap(OptionalUnion.InnerType(receiver) ?? receiver);

        if(held is not (TypeParameter or AbstractType or ConstructedType { Definition: AbstractType }))
        {
            return [];
        }

        var slot = selected.SourceDeclaration ?? selected;
        var answers = Answers(clones, held, slot.Name, typeArguments, interner, reads);
        var admitted = Answers(clones, held, slot.Name, typeArguments, interner);
        return answers.Where(answer => !admitted.Exists(each => ReferenceEquals(each.Slot, answer.Slot))
                && answers.Exists(origin => ReferenceEquals(origin.Slot, slot) && origin.Signature == answer.Signature && !Hides(origin, answer) && !Hides(answer, origin)))
            .Select(answer => answer.Slot);
    }

    private static List<Answer> Answers(CloneDerivation clones,
        IMistType held, string name, IReadOnlyList<IMistType> typeArguments, TypeInterner interner, Func<TypeParameterConstraint, bool>? reads = null)
    {
        var closings = new List<IMistType>();
        var answers = new List<Answer>();

        foreach(var (closing, definition, substitution) in AbstractInheritance.Reached(held is TypeParameter parameter ? Bounds(parameter, []) : [held], interner: null))
        {
            if(closings.Exists(seen => ContextKeys.Same(seen, closing)))
            {
                continue;
            }

            closings.Add(closing);

            foreach(var candidate in definition.MethodsList.Where(each => !each.Modifiers.IsStatic && each.Name == name))
            {
                if(OverloadSignature.Of(candidate, substitution, interner: null) is { } signature
                    && Admits(clones, candidate, substitution.WithAssociatedTypes(held, interner), typeArguments, interner, reads))
                {
                    answers.Add(new Answer(closing, candidate, signature, ValuePack.Expand(candidate.ParametersList, substitution, interner: null)));
                }
            }
        }

        return answers;
    }

    internal static bool Admits(CloneDerivation clones,
        Method slot, TypeSubstitution substitution, IReadOnlyList<IMistType> typeArguments, TypeInterner interner, Func<TypeParameterConstraint, bool>? reads = null)
    {
        var closing = substitution.Extend(TypeSubstitution.ForMethod(slot, typeArguments));

        return slot.TypeParametersList.Take(typeArguments.Count).Concat(slot.EnclosingConditions).All(condition => ConstraintAnalyzer.Admits(
            new TypeArgumentClosing(condition, closing.Apply(condition.EnclosingParameter ?? condition, interner), slot.DeclarationNode!, closing),
            interner, clones, reads));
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

    private static bool Rivals(Answer origin, Answer other, IReadOnlyList<Expression>? arguments)
    {
        if(arguments is not null && (!ValuePack.AcceptsCount(other.Parameters, arguments.Count)
            || CallForm.Prefer(CallForm.Of(origin.Parameters, arguments), CallForm.Of(other.Parameters, arguments)) != 0))
        {
            return false;
        }

        var count = arguments?.Count ?? origin.Parameters.Count;

        return !OverloadResolution.MoreSpecificSignature(origin.Slot, other.Slot, count)
            && !OverloadResolution.MoreSpecificSignature(other.Slot, origin.Slot, count);
    }

    private sealed record Answer(IMistType Closing, Method Slot, string Signature, IReadOnlyList<Parameter> Parameters);
}