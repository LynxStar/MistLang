using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The tuple of a union that a tuple value enters where C# would convert it to another whose refined slot the value
/// does not prove. C# reads <c>(IZed, Small)</c> as <c>(IZed, int)</c>, so it takes that one for a <c>(Zap, int)</c>
/// beside <c>(IPoke, int)</c>. Only the elements of a literal can be proven apart from their types. A value whose own
/// tuple C# selects rightly is left alone, and <see cref="Constituent"/> is null where no single other tuple holds the
/// value. <see cref="Refused"/> is the slot it does not prove.
/// </summary>
internal sealed record TupleEntry(IMistType? Constituent, IMistType Refused)
{
    private enum Fit
    {
        None,
        Unproven,
        Held,
    }

    public static TupleEntry? Of(Expression value, IMistType target, Func<Expression, IMistType, bool> proves)
    {
        if(Normalized(value.Type) is not ITupleType || value is TupleLiteralExpression { UnionEntry: not null } || Normalized(target) is not UnionType union)
        {
            return null;
        }

        var candidates = union.Constituents.Select(constituent => (Constituent: constituent, Fit: Fits(value, constituent, proves)))
            .Where(candidate => Normalized(candidate.Constituent) is ITupleType && candidate.Fit != Fit.None).ToList();
        if(candidates.TrueForAll(candidate => candidate.Fit == Fit.Held)
            || Selected([.. candidates.Select(candidate => candidate.Constituent)]) is not { } selected
            || candidates.Exists(candidate => ReferenceEquals(candidate.Constituent, selected) && candidate.Fit == Fit.Held)
            || candidates.Where(candidate => candidate.Fit == Fit.Held).Select(candidate => candidate.Constituent).ToList() is not { Count: > 0 } held)
        {
            return null;
        }

        return new TupleEntry(MostSpecific(held), Unproven(value, selected, proves).First());
    }

    public static IEnumerable<(Expression Element, IMistType Slot)> Unproven(Expression value, IMistType target)
    {
        return value is TupleLiteralExpression { UnionEntry: null } && Normalized(target) is UnionType union
            ? union.Constituents.Where(constituent => Fits(value, constituent, Unprovable) == Fit.Unproven)
                .SelectMany(constituent => Slots(value, constituent)).Where(pair => FitsSlot(pair.Element, pair.Slot, Unprovable) == Fit.Unproven)
            : [];
    }

    /// <summary>The elements of a tuple with the slots they enter, where the tuple of a union that takes them is settled by type.</summary>
    public static IReadOnlyList<(Expression Element, IMistType Slot)> Elements(Expression value, IMistType target)
    {
        if(Normalized(value.Type) is not ITupleType)
        {
            return [];
        }

        return Entered(value, target) is { } entered ? Paired(value, entered) ?? [] : [];
    }

    public static IMistType? Entered(Expression value, IMistType target)
    {
        return value is TupleLiteralExpression { UnionEntry: { } entry } ? entry.Constituent
            : Normalized(target) is UnionType union ? Settled(value, union)
            : target;
    }

    private static IMistType? Settled(Expression value, UnionType union)
    {
        var fits = union.Constituents.Where(constituent => Normalized(constituent) is ITupleType)
            .Select(constituent => (Constituent: constituent, Fit: Fits(value, constituent, Unprovable))).Where(candidate => candidate.Fit != Fit.None).ToList();

        return fits is [var only] ? only.Constituent
            : value is not TupleLiteralExpression && fits.Where(candidate => candidate.Fit == Fit.Held).ToList() is [var held] ? held.Constituent
            : null;
    }

    /// <summary>
    /// The tuples of a union that each take a tuple value by its type where none is more specific than the rest, so that
    /// nothing chooses between them. A constant counts by its value. Where C# itself finds one more specific than all, it takes
    /// that: an optional reference is the reference to it, so a tuple holding one may win there. C# also counts a refined slot
    /// by its base, as <paramref name="byBase"/> asks.
    /// </summary>
    public static IReadOnlyList<IMistType> Rivals(Expression value, IMistType target, bool byBase = false)
    {
        if(Normalized(value.Type) is not ITupleType || value is TupleLiteralExpression { UnionEntry: not null } || Normalized(target) is not UnionType union)
        {
            return [];
        }

        var taking = union.Constituents.Where(constituent => Normalized(constituent) is ITupleType && Takes(value, constituent)).ToList();
        var fits = union.Constituents.Where(constituent => taking.Contains(constituent)
            || (Normalized(constituent) is ITupleType && Fits(value, constituent, Unprovable) != Fit.None)).ToList();
        var rivals = byBase ? fits : taking;
        var told = fits.Where(constituent => !fits.Exists(other => !ReferenceEquals(constituent, other) && EmittedType.IsSame(constituent, other, interner: null))).ToList();
        return rivals.Count < 2 || MostSpecific(rivals) is not null || Selected(fits) is not null
            || told.Exists(constituent => EmittedType.IsSame(value.Type, constituent, interner: null)
                || told.TrueForAll(other => StandardConversion.Exists(constituent, other, interner: null)))
            ? []
            : rivals;
    }

    private static bool Takes(Expression value, IMistType target)
    {
        return Paired(value, target) is { } pairs ? pairs.All(pair => Takes(pair.Element, pair.Slot))
            : FitsSlot(value, target, Unprovable) == Fit.Held ? PlainConstituent.Reaches(value.Type, target) || ConstantConversion.Fits(value, target)
            : Normalized(target) is UnionType union && union.Constituents.Any(constituent => Takes(value, constituent));
    }

    public static bool HoldsRefinedSlot(IMistType? target)
    {
        return target is not null && Normalized(target) is UnionType union && union.Constituents.Any(constituent => Normalized(constituent) is ITupleType tuple && Refines(tuple));
    }

    private static bool Refines(ITupleType tuple)
    {
        return tuple.ElementTypes.Any(slot => Requirement.Refined(slot) is not null || (Normalized(slot) is ITupleType nested && Refines(nested)));
    }

    private static bool Unprovable(Expression element, IMistType slot)
    {
        return false;
    }

    private static IEnumerable<IMistType> Unproven(Expression value, IMistType target, Func<Expression, IMistType, bool> proves)
    {
        return Slots(value, target).Where(pair => FitsSlot(pair.Element, pair.Slot, proves) == Fit.Unproven).Select(pair => pair.Slot);
    }

    private static IEnumerable<(Expression Element, IMistType Slot)> Slots(Expression value, IMistType target)
    {
        return Paired(value, target) is { } pairs ? pairs.SelectMany(pair => Slots(pair.Element, pair.Slot)) : [(value, target)];
    }

    private static Fit Fits(Expression value, IMistType target, Func<Expression, IMistType, bool> proves)
    {
        if(Paired(value, target) is not { } pairs)
        {
            return FitsSlot(value, target, proves);
        }

        var fits = pairs.Select(pair => Fits(pair.Element, pair.Slot, proves)).ToList();
        return fits.Contains(Fit.None) ? Fit.None : fits.Contains(Fit.Unproven) ? Fit.Unproven : Fit.Held;
    }

    private static Fit FitsSlot(Expression element, IMistType slot, Func<Expression, IMistType, bool> proves)
    {
        if(ConversionClassifier.IsFree(element.Type, slot, interner: null))
        {
            return Fit.Held;
        }

        if(!PlainConstituent.Reaches(element.Type, slot) && !ConstantConversion.Fits(element, slot))
        {
            return Fit.None;
        }

        return Requirement.Refined(slot) is null || RefinementDecision.Satisfies(element, slot) || proves(element, slot) ? Fit.Held : Fit.Unproven;
    }

    private static IReadOnlyList<(Expression Element, IMistType Slot)>? Paired(Expression value, IMistType target)
    {
        if(Normalized(target) is not ITupleType to || Normalized(value.Type) is not ITupleType from
            || from.ElementTypes.Count != to.ElementTypes.Count || from.ElementTypes.Concat(to.ElementTypes).Any(element => element is SpreadType))
        {
            return null;
        }

        return [.. to.ElementTypes.Select((slot, i) => (value is TupleLiteralExpression literal ? literal.Elements[i] : new ElementReadExpression(value.Node, from.ElementTypes[i]), slot))];
    }

    private static IMistType? Selected(List<IMistType> constituents)
    {
        return MostSpecific([.. constituents.Where(constituent => !constituents.Exists(other => !ReferenceEquals(constituent, other)
            && IsWithin(constituent, other) && IsWithin(other, constituent)))]);
    }

    private static IMistType? MostSpecific(List<IMistType> constituents)
    {
        return constituents.Find(constituent => constituents.TrueForAll(other => IsWithin(constituent, other)));
    }

    private static bool IsWithin(IMistType from, IMistType to)
    {
        return (Normalized(from), Normalized(to)) is (ITupleType source, ITupleType target)
            ? source.ElementTypes.Count == target.ElementTypes.Count && source.ElementTypes.Zip(target.ElementTypes).All(pair => IsWithin(pair.First, pair.Second))
            : PlainConstituent.Reaches(from, to);
    }

    private static IMistType Normalized(IMistType type)
    {
        return ConversionClassifier.Normalized(type, interner: null);
    }
}