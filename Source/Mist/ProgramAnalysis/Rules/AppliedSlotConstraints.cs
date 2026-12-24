using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// A constructor constraint that takes a slot with type parameters, as <c>new(H of int)</c>, closed on what the conformer
/// fills that slot with, which <see cref="TypeSlots.Closing"/> does not bind. C# spells the slot as its bound, in one
/// public interface the filler answers, so the constraint is closed only where that spelling still names the filler's
/// constructor: not where an input is less accessible than the interface, where a type parameter promises its
/// constructor over the filler rather than the bound, or where the filler's definition, which carries the interface for
/// all its closings, cannot name the spelling. Left open, no filler satisfies it. Where the bound reaches a second
/// constructor the interface cannot tell them apart, so a slot is built through a factory its conformer chooses
/// (<see cref="ReachesSeveral"/>), and a method's type parameter, which no conformer fills, is left open.
/// </summary>
internal static class AppliedSlotConstraints
{
    public static TypeParameterConstraint Closed(
        TypeParameterConstraint constraint, IMistType filler, IMistType closing, TypeSubstitution substitution, IMistType conformer, TypeInterner interner, bool fillsSlot)
    {
        if(constraint is not ConstructorConstraint { ParameterTypes: var written } || !written.Any(TypeSlots.IsApplied))
        {
            return constraint;
        }

        var filled = written.Select(type => TypeSlots.IsApplied(type)
            ? TypeSlots.Applied(substitution.Apply(type, interner), closing, conformer) : substitution.Apply(type, interner)).ToList();
        var spelled = written.Select(type => TypeSlots.Bound(type) ?? type).ToList();
        var isAnswered = spelled.TrueForAll(IsNameable) && (filler is TypeParameter
            ? spelled.Zip(filled).All(pair => ConversionRelation.IsIdentity(pair.First, pair.Second))
            : IsSpelled(filler, filled, [.. written.Select(type => TypeSlots.IsApplied(type) ? substitution.Apply(TypeSlots.Bound(type) ?? type, interner) : null)], interner, fillsSlot));

        return isAnswered ? new ConstructorConstraint(filled) : constraint;
    }

    private static bool IsNameable(IMistType spelled)
    {
        return TypeParameterOccurrences.In(spelled).Count > 0
            || Declarations.Effective(spelled) == Accessibility.Public;
    }

    public static IMistType? Spelling(IMistType declared, TypeSubstitution closing, IMistType spelled, TypeInterner? interner)
    {
        return Widened(declared).FirstOrDefault(type => ConversionRelation.IsIdentity(closing.Apply(type, interner), spelled))
            ?? (TypeParameterOccurrences.In(spelled).Count == 0 ? spelled : null);
    }

    public static List<Constructor> Reached(IMistType filler, IReadOnlyList<IMistType> filled, IReadOnlyList<IMistType?> bounds, TypeInterner? interner)
    {
        var closing = TypeSubstitution.ForReceiver(filler as ConstructedType);
        return Definition(filler) is ConcreteType concrete ? concrete.ConstructorsList.FindAll(isReached) : [];

        bool isReached(Constructor constructor)
        {
            return ConstructorConstraintSelection.IsOffered(constructor, filled.Count)
                && constructor.ParametersList.Select((parameter, i) => reaches(parameter.Type, filled[i], bounds[i])).All(same => same);
        }

        bool reaches(IMistType declared, IMistType input, IMistType? bound)
        {
            var closed = closing.Apply(declared, interner);
            return declared is TypeParameter || (bound is null
                ? ConstructorConstraintSelection.IsSameInput(closed, input) || (TypeParameterOccurrences.In(declared).Count > 0 && IsSameDefinition(declared, input))
                : ConversionRelation.IsImplicit(closed, bound) || Widened(declared).Any(type => IsSameDefinition(type, bound)));
        }
    }

    public static bool ReachesSeveral(IMistType filler, IReadOnlyList<IMistType> written, Func<IMistType, IMistType> close)
    {
        return written.Any(TypeSlots.IsApplied) && Reached(filler, [.. written.Select(close)],
            [.. written.Select(type => TypeSlots.IsApplied(type) ? close(TypeSlots.Bound(type) ?? type) : null)], interner: null).Count > 1;
    }

    private static bool IsSpelled(IMistType filler, List<IMistType> filled, List<IMistType?> bounds, TypeInterner interner, bool fillsSlot)
    {
        var closing = TypeSubstitution.ForReceiver(filler as ConstructedType);
        var reached = Reached(filler, filled, bounds, interner);

        return reached.Count > 1 ? fillsSlot : reached.TrueForAll(constructor => constructor.ParametersList.Zip(bounds).All(pair =>
            pair.Second is null || Spelling(pair.First.Type, closing, pair.Second, interner) is not null));
    }

    private static IEnumerable<IMistType> Widened(IMistType declared)
    {
        var seen = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);
        var pending = new Queue<IMistType>([declared]);

        while(pending.TryDequeue(out var type))
        {
            yield return type;

            foreach(var wider in !seen.Add(Definition(type)) ? []
                : type is TypeParameter parameter ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType)
                : ConversionRelation.Bases(type))
            {
                pending.Enqueue(wider);
            }
        }
    }

    private static bool IsSameDefinition(IMistType left, IMistType right)
    {
        return ReferenceEquals(Definition(left), Definition(right));
    }

    private static IMistType Definition(IMistType type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type;
    }
}