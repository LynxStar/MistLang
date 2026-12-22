using System.Globalization;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// What a runtime test must check beyond the C# type it names, because <see cref="LengthErasure"/> drops a
/// concrete length from that spelling: <c>int[3]</c> tests as <c>int[] { Length: 3 }</c>, and a tuple
/// carries its elements' checks. Without them a test succeeds for every length and binds a value whose type
/// promises one it does not have. Written as property-clause MEMBERS so a pattern with members of its own
/// merges both into the one clause C# allows after a type.
/// <para>
/// A sequence whose ELEMENTS carry an erased length has no such clause: C# has no pattern for "every
/// element", so <see cref="UnstatedElements"/> names it for the caller to refuse rather than emit a test
/// that checks the outer length and promises the inner one.
/// </para>
/// </summary>
internal static class ErasedShape
{
    public static IReadOnlyList<string> Members(IMistType type)
    {
        switch(Unwrapped(type))
        {
            case ConstructedType constructed when SlotBases.Answered(constructed) is not null:
                return constructed.Definition is AbstractType ? [] : [.. SlotBases.Getters((MemberType)constructed.Definition)
                    .Where(slot => constructed.TypeArguments[slot.Ordinal] is LiftedType)
                    .Select(slot => $"{SlotBases.Getter(slot)}: {DependentCarrierNames.Literal(((LiftedType)constructed.TypeArguments[slot.Ordinal]).Value)}")];

            case ConstructedType constructed when LengthErasure.ErasedLength(constructed) is { } length:
                return [$"Length: {length.ToString(CultureInfo.InvariantCulture)}"];

            case ConstructedType constructed when UnknownClosings.Of(constructed) is null && AbstractClosingEmitter.Closing(constructed) is null:
                return [.. LiteralSlots(constructed).Select(slot => $"{slot.Member}: {slot.Literal}")];

            case ITupleType tuple:
                var elements = TypeNameEmitter.Expand(tuple.ElementTypes);
                var members = new List<string>();

                for(var i = 0; i < elements.Count; i++)
                {
                    if(Subpattern(elements[i]) is { } element)
                    {
                        members.Add($"{ValueTupleNesting.Path(i)}: {element}");
                    }
                }

                return members;

            default:
                return [];
        }
    }

    public static IEnumerable<(string Member, string Literal)> LiteralSlots(ConstructedType closing)
    {
        return SlotRoutes.ValueRouted(closing.Definition)
            .Where(slot => SlotRoutes.Argument(closing, slot) is LiftedType)
            .Select(slot => (SlotRoutes.Hidden(slot), DependentCarrierNames.Literal(((LiftedType)SlotRoutes.Argument(closing, slot)!).Value)));
    }

    public static string Tested(IMistType type)
    {
        var spelled = TypeNameEmitter.EmitAsPatternType(type);
        var members = Members(type);

        return members.Count == 0 ? spelled : $"{spelled} {Clause(members)}";
    }

    public static string Clause(IEnumerable<string> members)
    {
        return $"{{ {string.Join(", ", members)} }}";
    }

    public static IMistType? UnstatedElements(IMistType type, bool checksTupleSlots = false)
    {
        return Unwrapped(type) switch
        {
            ConstructedType constructed when LengthErasure.IsLengthIndexed(constructed) =>
                Subpattern(constructed.TypeArguments[0]) is null && !RuntimeLength(constructed.TypeArguments[0])
                    ? UnstatedElements(constructed.TypeArguments[0])
                    : constructed,
            ConstructedType constructed when constructed.TypeArguments.Any(Routed) => constructed,
            ITupleType tuple => TypeNameEmitter.Expand(tuple.ElementTypes)
                .Select(element => !checksTupleSlots && RuntimeRouted(element) ? tuple : UnstatedElements(element, checksTupleSlots))
                .FirstOrDefault(found => found is not null),
            UnionType union when OptionalUnion.InnerType(union) is { } inner => UnstatedElements(inner),
            _ => null,
        };
    }

    /// <summary>
    /// Whether a value-routed closing sits anywhere in <paramref name="type"/>: a test against a type
    /// that holds one as an argument could check nothing of the slot, which only the instance carries.
    /// </summary>
    private static bool Routed(IMistType type)
    {
        return Unwrapped(type) switch
        {
            ConstructedType constructed => SlotRoutes.ValueRouted(constructed.Definition).Count > 0 || constructed.TypeArguments.Any(Routed),
            ITupleType tuple => tuple.ElementTypes.Any(Routed),
            UnionType union => union.Constituents.Any(Routed),
            _ => false,
        };
    }

    private static bool RuntimeLength(IMistType type)
    {
        return Unwrapped(type) is ConstructedType constructed && LengthErasure.RuntimeLength(constructed) is not null;
    }

    private static bool RuntimeRouted(IMistType type)
    {
        return Unwrapped(type) is ConstructedType constructed
            && SlotRoutes.ValueRouted(constructed.Definition).Any(slot =>
                SlotRoutes.Argument(constructed, slot) is CapturedValue or TypeParameter);
    }

    private static string? Subpattern(IMistType type)
    {
        if(Unwrapped(type) is UnionType union && OptionalUnion.InnerType(union) is { } inner)
        {
            return Subpattern(inner) is { } present ? $"null or {present}" : null;
        }

        var members = Members(type);

        return members.Count == 0 ? null : Clause(members);
    }

    internal static IMistType Unwrapped(IMistType type)
    {
        return TypeNameEmitter.Closed(type) switch
        {
            TypeAlias { AliasedType: { } aliased } => Unwrapped(aliased),
            RefinedType refined => Unwrapped(refined.BaseType),
            var closed => closed,
        };
    }
}