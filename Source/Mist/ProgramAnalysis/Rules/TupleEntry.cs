using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed record TupleEntry(IMistType? Constituent, IMistType Refused)
{
    public static TupleChoices? Choices(IUnionRepresentation? representation, Expression value, IMistType target)
    {
        return Normalized(value.Type) is ITupleType && value is not TupleLiteralExpression { UnionEntry: not null } && Normalized(target) is UnionType union
            ? TupleChoices.Bind(representation, value, target, union, Satisfies)
            : null;
    }

    public static TupleEntry? Of(TupleChoices? choices, Func<Expression, IMistType, bool> proves)
    {
        if(choices?.Preferred() is not { } selected)
        {
            return null;
        }

        var held = choices.Tuples().Where(choice => choice.Required.All(pair => proves(pair.Element, pair.Slot)))
            .Select(choice => choice.Entry.Constituent).ToList();
        if(held.Count == 0 || held.Contains(selected.Entry.Constituent))
        {
            return null;
        }

        var refused = selected.Required.First(pair => !proves(pair.Element, pair.Slot));
        return new TupleEntry(TupleChoices.MostSpecific(held), refused.Slot);
    }

    public static IEnumerable<(Expression Element, IMistType Slot)> Unproven(TupleChoices choices)
    {
        return choices.Value is TupleLiteralExpression ? choices.Fits.SelectMany(choice => choice.Required).Select(slot => (slot.Element, slot.Slot)) : [];
    }

    public static IReadOnlyList<(Expression Element, IMistType Slot)> Elements(IUnionRepresentation? representation, Expression value, IMistType target)
    {
        if(Normalized(value.Type) is not ITupleType)
        {
            return [];
        }

        return Entered(representation, value, target) is { } entered ? TupleSlot.Paired(value, entered) ?? [] : [];
    }

    public static IMistType? Entered(IUnionRepresentation? representation, Expression value, IMistType target)
    {
        return value is TupleLiteralExpression { UnionEntry: { } entry } ? entry.Constituent
            : Normalized(target) is UnionType ? Choices(representation, value, target)?.Settled()
            : target;
    }

    public static IReadOnlyList<IMistType> Rivals(IEmittedConversions emitted, Expression value, IMistType target, bool byBase = false)
    {
        return Choices(emitted.Unions, value, target)?.Rivals(emitted.Unions, byBase, Satisfies) ?? [];
    }

    public static bool HoldsRefinedSlot(IMistType? target)
    {
        return target is not null && Normalized(target) is UnionType union && union.Constituents.Any(constituent => Normalized(constituent) is ITupleType tuple && Refines(tuple));
    }

    private static bool Refines(ITupleType tuple)
    {
        return tuple.ElementTypes.Any(slot => Requirement.Refined(slot) is not null || (Normalized(slot) is ITupleType nested && Refines(nested)));
    }

    private static bool Satisfies(Expression element, IMistType slot)
    {
        return Requirement.Refined(slot) is null || RefinementDecision.Satisfies(element, slot);
    }

    private static IMistType Normalized(IMistType type)
    {
        return ConversionClassifier.Normalized(type, interner: null);
    }
}