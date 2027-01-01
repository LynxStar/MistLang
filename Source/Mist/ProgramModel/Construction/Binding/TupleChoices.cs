using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record TupleChoice(UnionEntry Entry, IReadOnlyList<TupleSlot> Required);

// Runtime selection erases refinements. A proof can therefore need an alternative
// that would only be entered if the conversion explicitly named it.
internal sealed record TupleChoices(Expression Value, IMistType Target, UnionConversion Conversion, IReadOnlyList<TupleChoice> Fits)
{
    public static TupleChoices Bind(IUnionRepresentation? representation, Expression value, IMistType target, UnionType union, Func<Expression, IMistType, bool> satisfies)
    {
        return Bind(UnionConversion.Bind(representation, value, union), value, target, satisfies);
    }

    public static TupleChoices Bind(UnionConversion conversion, Expression value, IMistType target, Func<Expression, IMistType, bool> satisfies)
    {
        var fits = conversion.Entries.Where(entry => entry.Slots.All(slot => slot.Free || slot.Reached))
            .Select(entry => new TupleChoice(entry, [.. entry.Slots.Where(slot => !slot.Free && !satisfies(slot.Element, slot.Slot))]));
        return new TupleChoices(value, target, conversion, [.. fits]);
    }

    public IEnumerable<TupleChoice> Tuples()
    {
        return Fits.Where(choice => Normalized(choice.Entry.Constituent) is ITupleType);
    }

    public IMistType? Settled()
    {
        var tuples = Tuples().ToList();
        return tuples is [var only] ? only.Entry.Constituent
            : Value is not TupleLiteralExpression && tuples.FindAll(choice => choice.Required.Count == 0) is [var held] ? held.Entry.Constituent
            : null;
    }

    public TupleChoice? Preferred()
    {
        var selected = Selected([.. Tuples().Select(choice => choice.Entry.Constituent)]);
        return Fits.FirstOrDefault(choice => ReferenceEquals(choice.Entry.Constituent, selected));
    }

    public IReadOnlyList<IMistType> Rivals(IUnionRepresentation representation, bool byBase, Func<Expression, IMistType, bool> satisfies)
    {
        var entries = Conversion.Entries.Where(entry => Normalized(entry.Constituent) is ITupleType).ToList();
        var taking = entries.FindAll(entry => entry.Slots.All(slot => slot.Takes(satisfies)));
        var members = entries.Where(entry => taking.Contains(entry) || Fits.Any(choice => ReferenceEquals(choice.Entry, entry)))
            .Select(entry => entry.Constituent).ToList();
        var rivals = byBase ? members : taking.ConvertAll(entry => entry.Constituent);
        return rivals.Count < 2 || MostSpecific(rivals) is not null || Selected(members) is not null
            || representation.ResolvesAmbiguity(Value.Type, members) ? [] : rivals;
    }

    private static IMistType? Selected(List<IMistType> constituents)
    {
        return MostSpecific([.. constituents.Where(constituent => !constituents.Exists(other => !ReferenceEquals(constituent, other)
            && IsWithin(constituent, other) && IsWithin(other, constituent)))]);
    }

    public static IMistType? MostSpecific(IReadOnlyList<IMistType> constituents)
    {
        return constituents.FirstOrDefault(constituent => constituents.All(other => IsWithin(constituent, other)));
    }

    private static bool IsWithin(IMistType from, IMistType to)
    {
        return (Normalized(from), Normalized(to)) is (ITupleType source, ITupleType target)
            ? source.ElementTypes.Count == target.ElementTypes.Count && source.ElementTypes.Zip(target.ElementTypes).All(pair => IsWithin(pair.First, pair.Second))
            : UnionConversion.Reaches(from, to);
    }

    private static IMistType Normalized(IMistType type)
    {
        return ConversionClassifier.Normalized(type, interner: null);
    }
}