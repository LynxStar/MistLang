using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed record TupleEntry(IMistType? Constituent, IMistType Refused)
{
    public static TupleChoices? Choices(IUnionRepresentation? representation, Expression value, IMistType target, UnionConversion? conversion = null)
    {
        return Normalized(value.Type) is ITupleType && value is not TupleLiteralExpression { UnionEntry: not null } && Normalized(target) is UnionType union
            ? TupleChoices.Bind(conversion ?? UnionConversion.Bind(representation, value, union), value, target, Satisfies)
            : null;
    }

    public static TupleEntry? Of(TupleChoices? choices, Func<Expression, IMistType, bool> proves)
    {
        if(choices?.Preferred() is not { } selected)
        {
            return null;
        }

        var held = new List<IMistType>();
        IMistType? refused = null;
        foreach(var choice in choices.Tuples())
        {
            var failure = choice.Required.FirstOrDefault(pair => !proves(pair.Element, pair.Slot));
            if(failure is null)
            {
                held.Add(choice.Entry.Constituent);
            }
            else if(ReferenceEquals(choice, selected))
            {
                refused = failure.Slot;
            }
        }

        return held.Count == 0 || refused is null ? null : new TupleEntry(TupleChoices.MostSpecific(held), refused);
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