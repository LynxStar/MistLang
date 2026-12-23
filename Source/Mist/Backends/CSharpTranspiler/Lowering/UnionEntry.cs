using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a value enters a union carrier holding constituents C# cannot tell apart. <c>int[3]</c> and
/// <c>int[5]</c> are distinct Mist types that both spell <c>int[]</c>, and C# selects a user-defined
/// conversion by the CLR type alone: two implicit operators from <c>int[]</c> are a duplicate, and one
/// would have to choose a tag the C# value cannot show. So such a constituent is entered through a named
/// factory, picked here from the value's Mist type -- the constituent identical to it, else the only one
/// it reaches for free. A value no single constituent claims is left to C#, which refuses it, except where
/// the value itself selects among refinements: see <see cref="Refinements"/>. A base closed with a lease qualification
/// does not contest the only unqualified constituent that claims the value. A constituent spelled as an interface, an abstract's
/// closing or one <see cref="SlotBases"/> answers, or as <c>object</c>, takes a factory too, since C# declares no
/// user-defined conversion from an interface or from a base type.
/// </summary>
internal static class UnionEntry
{
    public static string? Factory(IMistType from, IMistType? slot)
    {
        if(slot is null
            || Carrier(slot) is not { } union
            || Carrier(from) is not null
            || Entered(TypeNameEmitter.Closed(from), union) is not { } constituent
            || !NeedsFactory(union, constituent))
        {
            return null;
        }

        return $"{UnionCarriers.Reference(union)}.{UnionCarrierNames.EntryFactory(constituent, union)}";
    }

    /// <summary>C# will not chain the enum's operator, which reaches only its underlying type, into the carrier's.</summary>
    public static IMistType? Unwrapped(IMistType from, IMistType? slot)
    {
        if(slot is null
            || Carrier(slot) is not { } union
            || Unaliased(TypeNameEmitter.Closed(from)) is not EnumType { UnderlyingType: { } underlying } enumType
            || union.Constituents.Any(constituent => ReferenceEquals(Unaliased(constituent), enumType))
            || (Carrier(underlying) is { } own && UnionCarrierNames.CarrierName(own) == UnionCarrierNames.CarrierName(union)))
        {
            return null;
        }

        return underlying;
    }

    public static string? Decomposed(SyntaxNode node, IMistType from, IMistType? slot, string bound)
    {
        if(TypeNameEmitter.TupleSlots(slot) is not { Count: > 1 } slots
            || TypeNameEmitter.TupleSlots(from) is not { } elements
            || elements.Count != slots.Count)
        {
            return null;
        }

        var parts = new string[elements.Count];
        var entered = false;

        for(var i = 0; i < elements.Count; i++)
        {
            var read = $"{bound}.Item{i + 1}";

            if(Spelled(new ElementReadExpression(node, elements[i]), slots[i]) is var (before, after))
            {
                parts[i] = $"{before}{read}{after}";
                entered = true;
            }
            else if(Factory(elements[i], slots[i]) is { } factory)
            {
                parts[i] = $"{factory}({read})";
                entered = true;
            }
            else if(Decomposed(node, elements[i], slots[i], read) is { } nested)
            {
                parts[i] = nested;
                entered = true;
            }
            else if(BodyEmitter.EnteringBase(elements[i], slots[i]) is var (opening, closing))
            {
                parts[i] = $"{opening}{read}{closing}";
                entered = true;
            }
            else
            {
                parts[i] = read;
            }
        }

        return entered ? $"({string.Join(", ", parts)})" : null;
    }

    private static (string Opening, string Closing)? Spelled(ElementReadExpression element, IMistType slot)
    {
        if(SlotPredicates.EnteringTuple(element, slot) is var (_, opening, closing))
        {
            return (opening, closing);
        }

        return ConversionClassifier.Normalized(slot, interner: null) is UnionType union
            && PlainConstituent.Converted(element, union) is { } selected && Requirement.Refined(selected) is not null && !RefinementDecision.Satisfies(element, selected)
            && !union.Constituents.Any(constituent => Requirement.Refined(constituent) is not null && RefinementDecision.Satisfies(element, constituent))
            && PlainConstituent.Admits(slot, element, PlainEntry.Conversion, out var plain) && plain is not null
                ? SlotPredicates.Spelled(plain, slot, element.Type)
                : null;
    }

    public static (IMistType Constituent, string Entry)? Arm(IMistType from, IMistType? slot)
    {
        if(slot is null
            || Carrier(slot) is not { } union
            || Carrier(from) is not null
            || Entered(TypeNameEmitter.Closed(from), union) is not { } constituent)
        {
            return null;
        }

        return (constituent, Entry(constituent, union, slot));
    }

    private static string Entry(IMistType constituent, UnionType union, IMistType slot)
    {
        return NeedsFactory(union, constituent)
            ? $"{UnionCarriers.Reference(union)}.{UnionCarrierNames.EntryFactory(constituent, union)}"
            : $"({TypeNameEmitter.Emit(slot)})";
    }

    /// <summary>
    /// The refined constituents a value of no constituent's type may satisfy, as Stage 5 reads them. The value
    /// selects the first whose predicate it satisfies (type-unions spec Requirement 10.5), and Stage 5 has proved
    /// there is one. The constituent C#'s own operators would select comes first, so a value it places rightly stays
    /// there. Empty where that one is unrefined, since it holds every value, and where fewer than two could take it.
    /// </summary>
    public static IReadOnlyList<(IMistType Constituent, string Entry)> Refinements(Expression value, IMistType? slot)
    {
        var from = TypeNameEmitter.Closed(value.Type);

        if(slot is null || Carrier(slot) is not { } union || Carrier(from) is not null || Entered(from, union) is not null)
        {
            return [];
        }

        var plain = Requirement.Unrefined(from);
        var placed = Placed(value, Unwrapped(from, slot) ?? plain, union);

        if(placed is not null && Requirement.Refined(placed) is null)
        {
            return [];
        }

        var admitting = union.Constituents.Where(constituent => Requirement.Refined(constituent) is not null
            && (ConversionClassifier.Classify(plain, Requirement.Unrefined(constituent)) is ConversionKind.Identity or ConversionKind.Implicit
                || ConstantConversion.Fits(value, constituent))).ToList();

        return admitting.Count < 2
            ? []
            : [.. admitting.OrderByDescending(constituent => ReferenceEquals(constituent, placed))
                .ThenBy(constituent => Distance(plain, Requirement.Unrefined(constituent), admitting))
                .Select(constituent => (constituent, Entry(constituent, union, slot)))];
    }

    private static IMistType? Placed(Expression value, IMistType from, UnionType union)
    {
        var constant = ConstantArithmetic.Value(value);
        var applicable = union.Constituents.Where(constituent => !NeedsFactory(union, constituent)
            && (ConversionRelation.IsWithinAsItself(from, Requirement.Unrefined(constituent))
                || (constant is { } folded && ConstantConversion.Fits(folded, from, constituent)))).ToList();

        return applicable.Find(constituent => ConversionRelation.IsIdentity(from, Requirement.Unrefined(constituent)))
            ?? applicable.Find(constituent => applicable.All(other =>
                ConversionRelation.IsWithinAsItself(Requirement.Unrefined(constituent), Requirement.Unrefined(other))));
    }

    private static int Distance(IMistType from, IMistType to, IReadOnlyList<IMistType> among)
    {
        if(ConversionClassifier.Classify(from, to) is not (ConversionKind.Identity or ConversionKind.Implicit))
        {
            return int.MaxValue;
        }

        return ConversionRelation.IsIdentity(from, to)
            ? 0
            : among.Count(other => ConversionClassifier.IsFree(Requirement.Unrefined(other), to, interner: null));
    }

    public static bool NeedsFactory(UnionType union, IMistType constituent)
    {
        var plain = Unaliased(constituent);
        return plain is AbstractType or ConstructedType { Definition: AbstractType } || SlotBases.Answered(plain) is not null || UnknownClosings.Of(plain) is not null
            || TypeNameEmitter.EmitErased(plain) == TypeNameEmitter.Emit(UnknownType.Instance) || SharesSpelling(union, constituent);
    }

    public static bool SharesSpelling(UnionType union, IMistType constituent, bool ignoreRefinements = false)
    {
        using var unannotated = TypeNameEmitter.Oblivious();
        var spelled = TypeNameEmitter.EmitErased(constituent);

        return UnionStorage.Members(union).Count(entry =>
            (!ignoreRefinements || TypeNameEmitter.Closed(entry.Member) is not RefinedType)
            && TypeNameEmitter.EmitErased(entry.Member) == spelled) > 1;
    }

    public static bool HasCoincidentEntries(UnionType union)
    {
        using var unannotated = TypeNameEmitter.Oblivious();
        var spellings = new HashSet<string>(StringComparer.Ordinal);
        return UnionStorage.Members(union).Any(entry => !spellings.Add(TypeNameEmitter.EmitErased(entry.Member)));
    }

    public static IMistType? Entered(IMistType from, UnionType union)
    {
        var normalized = ConversionClassifier.Normalized(from, interner: null);

        var key = UnionTypeKey.Of(normalized, keepsRoutedSlots: true);
        if(union.Constituents.FirstOrDefault(constituent => UnionTypeKey.Of(constituent, keepsRoutedSlots: true) == key) is { } identical)
        {
            return identical;
        }

        var claimants = union.Constituents.Where(constituent => ConversionClassifier.IsFree(from, constituent, interner: null))
            .DistinctBy(constituent => UnionTypeKey.Of(constituent), StringComparer.Ordinal).ToList();
        if(claimants.Count > 1)
        {
            _ = claimants.RemoveAll(constituent => Unaliased(constituent) is UnknownType);
        }

        return Sole(normalized, claimants, constituent => constituent);
    }

    public static T? Sole<T>(IMistType from, IReadOnlyList<T> claimants, Func<T, IMistType> member)
        where T : class
    {
        if(claimants is [var only])
        {
            return only;
        }

        return claimants.Where(claimant => !ConversionRelation.InheritsQualified(from, member(claimant))).ToList() is [var uncontested]
            ? uncontested
            : null
            ;
    }

    private static UnionType? Carrier(IMistType type)
    {
        return Unaliased(TypeNameEmitter.Closed(type)) is UnionType union && !OptionalUnion.IsOptional(union) ? union : null;
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }
}