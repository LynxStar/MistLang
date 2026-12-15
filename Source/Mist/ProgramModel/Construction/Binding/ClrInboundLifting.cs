using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Closes a CLR member's result over <c>| void</c> once its type parameters are known.
/// <para>
/// THE DECISION IS SPLIT ACROSS TWO PHASES BECAUSE NEITHER HALF KNOWS BOTH FACTS. Projection knows
/// the member came from the CLR but not what <c>T</c> will be, and cannot wrap a parameter there
/// without making an <c>int</c> list's element optional too. Substitution knows what <c>T</c>
/// became but not where the member came from. <see cref="MemberModifiers.IsClrProjected"/> carries
/// the first fact to the second place.
/// </para>
/// <para>
/// Applied only where a member's type is a RESULT. Parameters, inference and alias expansion
/// substitute through the same machinery and must not lift: Mist has no null to send, and a union
/// on a parameter gives overload resolution more candidates to be ambiguous between.
/// </para>
/// </summary>
internal static class ClrInboundLifting
{
    public static IMistType Close(
        MemberModifiers modifiers, IMistType substituted, IMistType voidType, TypeInterner? interner)
    {
        if(!modifiers.IsClrProjected || interner is null)
        {
            return substituted;
        }

        var closed = RunTimeClosings.Lift(substituted, voidType, interner);

        return modifiers.ClrResultIsNonNull || !IsReferenceType(closed)
            ? closed
            : OptionalLifting.Lift(closed, voidType, interner);
    }

    public static IMistType Close(
        LookupResult found, IMistType substituted, IMistType voidType, TypeInterner? interner)
    {
        var modifiers = found switch
        {
            FieldResult field => field.Field.Modifiers,
            PropertyResult property => property.Property.Modifiers,
            ExtensionPropertyResult extension => extension.Property.Modifiers,
            _ => default,
        };

        return Close(modifiers, substituted, voidType, interner);
    }

    public static List<IMistType> Parameters(
        IReadOnlyList<Parameter> parameters, List<IMistType> substituted, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return substituted.Select((type, i) => i < parameters.Count && i < arguments.Count
            ? Parameter(parameters[i], type, arguments[i].Type, interner)
            : type).ToList();
    }

    public static IMistType Parameter(Parameter parameter, IMistType substituted, IMistType? argument, TypeInterner interner)
    {
        if(!parameter.IsClrProjected
            || substituted is not ConstructedType { TypeArguments: [var element, var length] } array
            || Indexability.ArrayElement(array) is null
            || !RunTimeClosings.Qualifies(element)
            || (argument is null ? null : Indexability.ArrayElement(argument)) is not UnionType held
            || !OptionalUnion.ContainsVoid(held)
            || held.Constituents.Where(constituent => !OptionalUnion.IsVoid(constituent)).ToList() is not [ConstructedType present]
            || !ReferenceEquals(present.Definition, ((ConstructedType)Unaliased(element)).Definition))
        {
            return substituted;
        }

        return interner.GetOrCreateConstructedType(array.Definition, [held, length], array.Enclosing);
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }

    private static bool IsReferenceType(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed => IsReferenceType(constructed.Definition),
            TypeAlias { AliasedType: { } aliased } => IsReferenceType(aliased),
            ClassType or AbstractType => true,
            _ => false,
        };
    }
}