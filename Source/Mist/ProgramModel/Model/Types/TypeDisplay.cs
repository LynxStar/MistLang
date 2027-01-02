using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Types;

/// <summary>
/// Renders a type as Mist source spells it, for diagnostics. <see cref="IMistType.Name"/> is a
/// structural name built for identity: it reports a primitive by its Standard name and carries a
/// generic definition's arity marker, so a diagnostic using it names a type the user never wrote.
/// </summary>
internal static class TypeDisplay
{
    public static string Mist(IMistType type)
    {
        return Mist(type, spell: null);
    }

    public static string Mist(IMistType type, Func<ConstructedType, int, string?>? spell)
    {
        return TypeSpelling.Spell(type, TypeReading.Instance, SpellingMode.Source, writtenArguments: null,
            spell is null ? null : (closing, ordinal) => spell((ConstructedType)closing, ordinal));
    }

    /// <summary>
    /// The spelling overload resolution groups candidates by and the projection inspector prints. It keeps an erased
    /// span length and a pack's structural name, so correcting how a message spells either cannot regroup a member.
    /// </summary>
    public static string Structural(IMistType type)
    {
        return TypeSpelling.Spell(type, TypeReading.Instance, SpellingMode.Structural, writtenArguments: null, written: null);
    }

    public static string QualifiedMist(IMistType type, string? writtenArguments)
    {
        return TypeSpelling.Spell(type, TypeReading.Instance, SpellingMode.Qualified, writtenArguments, written: null);
    }

    /// <summary>
    /// The types of one message, spelled as <see cref="Mist(IMistType)"/> spells them except where two
    /// distinct type parameters it shows share a name -- an enclosing method's <c>T</c> beside the callee's --
    /// which are then named with their declaration, <c>T of method Api.Pick</c>. Where that still reads
    /// alike, as for two overloads' <c>T</c>, the declaration is spelled in full: the method's parameter
    /// types, the type's namespace. Only the parameters actually shown count.
    /// </summary>
    public static IReadOnlyList<string> Distinguished(IReadOnlyList<IMistType> types)
    {
        return TypeSpelling.Distinguished(types, TypeReading.Instance);
    }

    /// <summary>
    /// True when the type is a slot's argument standing alone, or holds a capture or <c>unknown</c>
    /// outside a slot: the type of a member declared by the dependent parameter, <c>meter.Value</c> on
    /// <c>public N Value</c>, which a program sees as the slot's domain. <c>string s = meter.Value;</c>
    /// is refused for an <c>int</c>, not for the <c>4</c> or the <c>n</c> the meter was closed with. A
    /// read of the slot itself, <c>ring.Capacity</c>, is typed by the slot's domain and never reaches
    /// here. Inside a slot the argument is the value itself and is spelled as written; so is a literal
    /// inside any other type, where the source could have written it and the model cannot tell that
    /// from a member's value inferred into the position.
    /// </summary>
    public static bool HoldsSlotRead(IMistType type)
    {
        return TypeSpelling.HoldsSlotRead(type, TypeReading.Instance);
    }
}