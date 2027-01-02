using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed record UnionEntry(IMistType Constituent, IMistType Shape, EntryOutcome Outcome, IReadOnlyList<TupleSlot> Slots) : IUnionCandidate
{
    IReadOnlyList<ITupleLeaf> IUnionCandidate.Slots => Slots;

    public UnionEntry WithOutcome(EntryOutcome outcome)
    {
        return outcome == Outcome ? this : this with { Outcome = outcome };
    }
}

internal sealed record UnionConversion(IMistType Source, UnionType Target, IReadOnlyList<UnionEntry> Entries)
{
    public static UnionConversion Bind(IUnionRepresentation? representation, Expression value, UnionType target)
    {
        return Bind(representation, value.Type, target, value);
    }

    public static UnionConversion Bind(IUnionRepresentation? representation, IMistType source, UnionType target, Expression? value)
    {
        var entries = new UnionEntry[target.Constituents.Count];
        for(var i = 0; i < entries.Length; i++)
        {
            var member = target.Constituents[i];
            entries[i] = new UnionEntry(member, ConvertedValue.Inner(member), EntryOutcome.RuledOut,
                value is not null && ReferenceEquals(source, value.Type) ? [.. TupleSlot.Bind(value, member)] : []);
        }

        var outcomes = UnionSelection.Bind(source, target, entries, new UnionFacts(representation, value));
        for(var i = 0; i < entries.Length; i++)
        {
            entries[i] = entries[i].WithOutcome(outcomes[i]);
        }

        return new UnionConversion(source, target, entries);
    }

    public static bool Reaches(IMistType from, IMistType to)
    {
        var (source, target) = (Bare(from), Bare(to));

        return ConversionClassifier.IsFree(source, target, interner: null) && !ConversionRelation.CopiesAClone(source, target)
            && !(Definition(source) is ConcreteType { IsIntrinsic: true } && Definition(target).FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName);
    }

    public static IMistType Bare(IMistType type)
    {
        return ConversionClassifier.Normalized(UnionMembers.Unwrapped(type), interner: null);
    }

    public static IMistType Definition(IMistType type)
    {
        return Bare(type) is ConstructedType constructed ? constructed.Definition : Bare(type);
    }
}