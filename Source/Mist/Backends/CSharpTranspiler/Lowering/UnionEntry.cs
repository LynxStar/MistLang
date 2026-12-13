using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How a value enters a union carrier holding constituents C# cannot tell apart. <c>int[3]</c> and
/// <c>int[5]</c> are distinct Mist types that both spell <c>int[]</c>, and C# selects a user-defined
/// conversion by the CLR type alone: two implicit operators from <c>int[]</c> are a duplicate, and one
/// would have to choose a tag the C# value cannot show. So such a constituent is entered through a named
/// factory, picked here from the value's Mist type -- the constituent identical to it, else the only one
/// it reaches for free. A value no single constituent claims is left to C#, which refuses it: choosing a
/// tag for it is a language decision, not a lowering. A constituent spelled as an interface, an abstract's
/// closing or one <see cref="SlotBases"/> answers, takes a factory too, since C# declares no user-defined
/// conversion from an interface.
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

        return $"{UnionCarrierNames.CarrierName(union)}.{UnionCarrierNames.EntryFactory(constituent, union)}";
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

    public static IReadOnlyList<IMistType>? Elements(IMistType? slot, TupleLiteralExpression literal)
    {
        return Slots(slot) is { } elements
            && elements.Count == literal.Elements.Count
            && literal.Elements.Where((element, i) => Enters(element, elements[i])).Any()
                ? elements
                : null
                ;
    }

    public static string? Decomposed(IMistType from, IMistType? slot, string bound)
    {
        if(Slots(slot) is not { Count: > 1 } slots
            || Unaliased(TypeNameEmitter.Closed(from)) is not ITupleType tuple
            || TypeNameEmitter.Expand(tuple.ElementTypes) is not { } elements
            || elements.Count != slots.Count)
        {
            return null;
        }

        var parts = new string[elements.Count];
        var entered = false;

        for(var i = 0; i < elements.Count; i++)
        {
            var read = $"{bound}.Item{i + 1}";

            if(Factory(elements[i], slots[i]) is { } factory)
            {
                parts[i] = $"{factory}({read})";
                entered = true;
            }
            else if(Decomposed(elements[i], slots[i], read) is { } nested)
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

    private static IReadOnlyList<IMistType>? Slots(IMistType? slot)
    {
        return slot is not null && Unaliased(TypeNameEmitter.Closed(slot)) is ITupleType tuple
            ? TypeNameEmitter.Expand(tuple.ElementTypes)
            : null
            ;
    }

    private static bool Enters(Expression value, IMistType slot)
    {
        return Factory(value.Type, slot) is not null
            || BodyEmitter.EnteringBase(value.Type, slot) is not null
            || (value is TupleLiteralExpression literal ? Elements(slot, literal) is not null : Decomposed(value.Type, slot, "") is not null);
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

        return (constituent, NeedsFactory(union, constituent)
            ? $"{UnionCarrierNames.CarrierName(union)}.{UnionCarrierNames.EntryFactory(constituent, union)}"
            : $"({TypeNameEmitter.Emit(slot)})");
    }

    public static bool NeedsFactory(UnionType union, IMistType constituent)
    {
        var plain = Unaliased(constituent);
        return plain is AbstractType or ConstructedType { Definition: AbstractType } || SlotBases.Answered(plain) is not null || SharesSpelling(union, constituent);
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
        if(union.Constituents.Where(constituent => UnionTypeKey.Of(constituent, keepsRoutedSlots: true) == key).ToList() is [var identical])
        {
            return identical;
        }

        return union.Constituents.Where(constituent => ConversionClassifier.IsFree(from, constituent, interner: null))
            .GroupBy(constituent => UnionTypeKey.Of(constituent), StringComparer.Ordinal).ToList() is [var reached]
            ? reached.First()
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