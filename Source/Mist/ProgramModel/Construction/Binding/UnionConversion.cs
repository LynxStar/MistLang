using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal enum EntryOutcome
{
    Selected,
    RuledOut,
    Possible,
}

internal sealed record UnionEntry(IMistType Constituent, IMistType Shape, EntryOutcome Outcome, IReadOnlyList<TupleSlot> Slots);

internal sealed record UnionConversion(IMistType Source, UnionType Target, IReadOnlyList<UnionEntry> Entries)
{
    public static UnionConversion Bind(IUnionRepresentation? representation, Expression value, UnionType target)
    {
        return Bind(representation, value.Type, target, value);
    }

    public static UnionConversion Bind(IUnionRepresentation? representation, IMistType source, UnionType target, Expression? value)
    {
        var literal = value as TupleLiteralExpression;
        var members = target.Constituents.Select(member => new UnionEntry(member, ConvertedValue.Inner(member), EntryOutcome.RuledOut,
            value is not null && ReferenceEquals(source, value.Type) ? [.. TupleSlot.Bind(value, member)] : [])).ToList();
        if(literal?.UnionEntry is { } entry && ReferenceEquals(source, literal.Type)
            && (ReferenceEquals(entry.Target, target) || ConversionRelation.IsIdentity(entry.Target, target))
            && members.Find(member => ReferenceEquals(member.Constituent, entry.Constituent) || ConversionRelation.IsIdentity(member.Constituent, entry.Constituent)) is { } bound)
        {
            return selected(bound);
        }

        if(representation is null)
        {
            return new UnionConversion(source, target, [.. members.Select(member => member with { Outcome = EntryOutcome.Possible })]);
        }

        var held = ConvertedValue.Inner(source);
        var candidates = held is ITupleType tuple
            ? members.FindAll(member => member.Shape is ITupleType shape && shape.ElementTypes.Count == tuple.ElementTypes.Count)
            : members;

        var alike = candidates.FindAll(member => candidates.Exists(other => !ReferenceEquals(other.Shape, member.Shape)
            && representation.Spelt(other.Shape, member.Shape)));
        if(alike.Count > 0)
        {
            var free = members.FindAll(member => ConversionClassifier.IsFree(held, member.Constituent, interner: null));
            var identical = free.FindAll(member => ConversionClassifier.Classify(held, member.Shape) is ConversionKind.Identity);
            var named = identical.Count == 1 ? identical : free;
            if(named.Count == 1 && alike.Exists(member => ReferenceEquals(member.Shape, named[0].Shape)))
            {
                return selected(named[0]);
            }
        }

        var reached = candidates.Where(member => !alike.Contains(member)).Select(member => (Member: member, Evidence: passes(member.Shape)))
            .Where(candidate => candidate.Evidence.CanPass).ToList();
        if(reached.FindAll(candidate => representation.Spelt(held, candidate.Member.Shape)) is [var exact])
        {
            return selected(exact.Member);
        }

        // Even one remaining candidate is only possible if the conversion to it is uncertain.
        var narrowest = reached.FindAll(candidate => reached.TrueForAll(other => representation.Check(candidate.Member.Shape, other.Member.Shape).CanPass));
        if(narrowest is [{ Evidence.IsProven: true } first] && reached.TrueForAll(other => representation.Check(first.Member.Shape, other.Member.Shape).IsProven))
        {
            return selected(first.Member);
        }

        return new UnionConversion(source, target, [.. members.Select(member => reached.Exists(candidate => ReferenceEquals(candidate.Member, member))
            ? member with { Outcome = EntryOutcome.Possible } : member)]);

        UnionConversion selected(UnionEntry chosen)
        {
            return new UnionConversion(source, target, [.. members.Select(member => ReferenceEquals(member, chosen)
                ? member with { Outcome = EntryOutcome.Selected } : member)]);
        }

        ConversionEvidence passes(IMistType member)
        {
            return value is not null && ReferenceEquals(source, value.Type) && (literal is not null || held is not ITupleType)
                ? representation.Check(value, member)
                : representation.Check(source, member);
        }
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