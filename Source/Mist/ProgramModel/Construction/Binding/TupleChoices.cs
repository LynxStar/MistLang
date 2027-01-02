using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record TupleChoice(UnionEntry Entry, IReadOnlyList<TupleSlot> Required) : ITupleFit
{
    IUnionCandidate ITupleFit.Entry => Entry;
    bool ITupleFit.Complete => Required.Count == 0;
}

// Runtime selection erases refinements. A proof can therefore need an alternative
// that would only be entered if the conversion explicitly named it.
internal sealed record TupleChoices(Expression Value, IMistType Target, UnionConversion Conversion, IReadOnlyList<TupleChoice> Fits)
{
    private static TupleSelection Selection { get; } = new(new Relations());

    public static TupleChoices Bind(IUnionRepresentation? representation, Expression value, IMistType target, UnionType union, Func<Expression, IMistType, bool> satisfies)
    {
        return Bind(UnionConversion.Bind(representation, value, union), value, target, satisfies);
    }

    public static TupleChoices Bind(UnionConversion conversion, Expression value, IMistType target, Func<Expression, IMistType, bool> satisfies)
    {
        var fits = new List<TupleChoice>();
        var proven = isProven;

        bool isProven(ITupleLeaf leaf)
        {
            var slot = (TupleSlot)leaf;
            return satisfies(slot.Element, slot.Slot);
        }

        foreach(var entry in conversion.Entries)
        {
            if(TupleSelection.Required(entry, proven) is { } required)
            {
                fits.Add(new TupleChoice(entry, [.. required.Cast<TupleSlot>()]));
            }
        }

        return new TupleChoices(value, target, conversion, [.. fits]);
    }

    public IEnumerable<TupleChoice> Tuples()
    {
        return Fits.Where(choice => Selection.IsTuple(choice.Entry.Constituent));
    }

    public IMistType? Settled()
    {
        return Selection.Settled(Fits, Value is TupleLiteralExpression);
    }

    public TupleChoice? Preferred()
    {
        return (TupleChoice?)Selection.Preferred(Fits);
    }

    public IReadOnlyList<IMistType> Rivals(IUnionRepresentation representation, bool byBase, Func<Expression, IMistType, bool> satisfies)
    {
        return Selection.Rivals(Conversion.Entries, Fits, byBase, leaf => ((TupleSlot)leaf).Takes(satisfies),
            members => representation.ResolvesAmbiguity(Value.Type, members));
    }

    public static IMistType? MostSpecific(IReadOnlyList<IMistType> constituents)
    {
        return Selection.MostSpecific(constituents);
    }

    private sealed class Relations : ITupleRelations
    {
        public IMistType Normalized(IMistType entity)
        {
            return ConversionClassifier.Normalized(entity, interner: null);
        }

        public bool Reaches(IMistType origin, IMistType destination)
        {
            return UnionConversion.Reaches(origin, destination);
        }
    }
}