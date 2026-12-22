using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// <see cref="Covered"/> refuses nothing C# would run, so an enum has no domain there: its arms are emitted
/// as equality guards, which C# never judges. <see cref="Admits"/> asks what values exist, so there an enum
/// is its variants, and a flags enum has one point more, <see cref="Rest"/>, for every value no member names.
/// </summary>
internal static class MatchedValues
{
    private static readonly Int128 UnsignedShift = (Int128)long.MinValue;

    public static bool Covered(IEnumerable<Pattern> earlier, Pattern later, IMistType input)
    {
        if(MatchedSpaces.Of(input) is not { } space || space.Read(later) is not { } reached || space.IsEmpty(reached))
        {
            return false;
        }

        var covered = space.Nothing;

        foreach(var pattern in earlier)
        {
            if(space.Read(pattern) is { } values && space.Or(covered, values) is { } joined)
            {
                covered = joined;
            }
        }

        return space.IsSubsetOf(reached, covered);
    }

    public static Admitted? Domain(IMistType input)
    {
        if(IntegralDomain(input) is { } integral)
        {
            return integral;
        }

        if(Requirement.Unrefined(input) is not EnumType enumType)
        {
            return null;
        }

        return Rest(enumType) is { } rest && Stated(input, enumType) is { } stated && !stated.Contains(rest)
            ? Members(enumType)
            : Variants(enumType);
    }

    public static long? Rest(EnumType enumType)
    {
        return enumType.IsFlags ? enumType.MembersList.Count : null;
    }

    /// <summary>
    /// The part of <see cref="Domain"/> a refinement type holds, null where its predicate has no exact reading.
    /// An enum's predicate states declared constants while its domain numbers variants by position, so each
    /// variant is asked for by its constant. A flags enum's predicate is read as an arm is, which places
    /// <see cref="Rest"/> as well.
    /// </summary>
    public static Admitted? Held(IMistType input)
    {
        if(Requirement.Unrefined(input) is EnumType { IsFlags: true } flags)
        {
            return Stated(input, flags);
        }

        if(Domain(input) is not { } domain || Requirement.OfType(input) is not { Bounds.Length: 0 } stated)
        {
            return null;
        }

        if(Requirement.Unrefined(input) is not EnumType enumType)
        {
            return domain.And(stated.Values);
        }

        var held = Admitted.Nothing;

        for(var i = 0; i < enumType.MembersList.Count; i++)
        {
            if(EnumConstants.Of(enumType, enumType.MembersList[i]) is not { } constant)
            {
                return null;
            }

            if(stated.Values.Contains(constant))
            {
                held = held.Or(Admitted.Exactly(i));
            }
        }

        return held;
    }

    public static Admitted? Admits(Pattern pattern, IMistType input)
    {
        if(IntegralDomain(input) is { } domain)
        {
            return Integral(domain, input).Read(pattern);
        }

        if(Requirement.Unrefined(input) is not EnumType enumType)
        {
            return null;
        }

        var variants = Variants(enumType);

        return new ValueAlgebra<Admitted>(
            variants, Admitted.Nothing,
            (left, right) => left.And(right), (left, right) => left.Or(right), values => values.Not().And(variants),
            (values, other) => values.IsSubsetOf(other),
            (primary, self) => primary switch
            {
                ComparisonPattern comparison => Variant(enumType, comparison),
                TypeTestPattern test when SameDomain(test.NarrowedType, input) => Tested(test, self),
                _ => null,
            }).Read(pattern);
    }

    public static ValueAlgebra<object>? Scalar(IMistType input)
    {
        if(IntegralDomain(input) is { } domain)
        {
            return Integral(domain, input).Erased();
        }

        if(Requirement.Unrefined(input).FullyQualifiedName == WellKnownTypes.UInt64.FullyQualifiedName)
        {
            return Ordered(Admitted.Everything, input, comparison => Unsigned(comparison.Bound) is { } shifted
                ? Requirement.Interval(comparison.Kind, shifted)
                : null).Erased();
        }

        return RealRequirement.KindOf(input) is { } kind
            ? new ValueAlgebra<RealSet>(
                RealSet.Everything(kind), RealSet.Nothing(kind),
                (left, right) => left.And(right), (left, right) => left.Or(right), values => values.Not(),
                (values, other) => values.IsSubsetOf(other),
                (primary, self) => primary switch
                {
                    ComparisonPattern comparison when Orders(comparison, input) => RealRequirement.Compared(comparison.Kind, comparison.Bound, kind),
                    TypeTestPattern test when SameDomain(test.NarrowedType, input) => Tested(test, self),
                    _ => null,
                }).Erased()
            : null;
    }

    private static bool Orders(ComparisonPattern comparison, IMistType input)
    {
        return comparison.Kind == ComparisonKind.Equal || Comparability.Supports(Requirement.Unrefined(input));
    }

    internal static T? Tested<T>(TypeTestPattern test, ValueAlgebra<T> algebra)
        where T : class
    {
        if(Requirement.Refined(test.NarrowedType) is null)
        {
            return algebra.Everything;
        }

        return test.Refinement is { } predicate ? algebra.Read(predicate) : null;
    }

    private static bool SameDomain(IMistType tested, IMistType input)
    {
        return Requirement.Unrefined(tested).FullyQualifiedName == Requirement.Unrefined(input).FullyQualifiedName;
    }

    private static ValueAlgebra<Admitted> Integral(Admitted domain, IMistType input)
    {
        return Ordered(domain, input, comparison => Requirement.Constant(comparison.Bound) is { } constant
            ? Requirement.Interval(comparison.Kind, constant).And(domain)
            : null);
    }

    private static ValueAlgebra<Admitted> Ordered(Admitted domain, IMistType input, Func<ComparisonPattern, Admitted?> compared)
    {
        return new ValueAlgebra<Admitted>(
            domain, Admitted.Nothing,
            (left, right) => left.And(right), (left, right) => left.Or(right), values => values.Not().And(domain),
            (values, other) => values.IsSubsetOf(other),
            (primary, self) => primary switch
            {
                ComparisonPattern comparison when Orders(comparison, input) => compared(comparison),
                TypeTestPattern test when SameDomain(test.NarrowedType, input) => Tested(test, self),
                _ => null,
            });
    }

    private static long? Unsigned(Expression bound)
    {
        var value = bound is LiteralExpression { Value: char character } ? (Int128)character : IntegralConstant.Fold(bound);

        return value is { } constant && constant >= ulong.MinValue && constant <= ulong.MaxValue
            ? (long)(constant + UnsignedShift)
            : null;
    }

    private static Admitted? Stated(IMistType input, EnumType enumType)
    {
        return input switch
        {
            RefinedType { Predicate: { } predicate } refined
                => Admits(predicate, enumType) is { } own && Stated(refined.BaseType, enumType) is { } beneath ? own.And(beneath) : null,
            RefinedType => null,
            TypeAlias { AliasedType: { } aliased } => Stated(aliased, enumType),
            _ => Variants(enumType),
        };
    }

    private static Admitted Variants(EnumType enumType)
    {
        return Rest(enumType) is { } rest ? Members(enumType).Or(Admitted.Exactly(rest)) : Members(enumType);
    }

    private static Admitted Members(EnumType enumType)
    {
        return Admitted.Between(0, enumType.MembersList.Count - 1);
    }

    private static Admitted? Variant(EnumType enumType, ComparisonPattern comparison)
    {
        if(comparison is not { Kind: ComparisonKind.Equal, Bound: MemberAccessExpression { Type: EnumType named } access }
            || named.FullyQualifiedName != enumType.FullyQualifiedName)
        {
            return null;
        }

        var index = enumType.MembersList.FindIndex(member => member.Name == access.MemberName);
        return index < 0 ? null : Admitted.Exactly(index);
    }

    private static Admitted? IntegralDomain(IMistType input)
    {
        var name = Requirement.Unrefined(input).FullyQualifiedName;

        return name == WellKnownTypes.Int32.FullyQualifiedName ? Admitted.Between(int.MinValue, int.MaxValue)
            : name == WellKnownTypes.Int64.FullyQualifiedName ? Admitted.Everything
            : name == WellKnownTypes.Int16.FullyQualifiedName ? Admitted.Between(short.MinValue, short.MaxValue)
            : name == WellKnownTypes.SByte.FullyQualifiedName ? Admitted.Between(sbyte.MinValue, sbyte.MaxValue)
            : name == WellKnownTypes.UInt32.FullyQualifiedName ? Admitted.Between(uint.MinValue, uint.MaxValue)
            : name == WellKnownTypes.UInt16.FullyQualifiedName ? Admitted.Between(ushort.MinValue, ushort.MaxValue)
            : name == WellKnownTypes.Byte.FullyQualifiedName ? Admitted.Between(byte.MinValue, byte.MaxValue)
            : name == WellKnownTypes.Char.FullyQualifiedName ? Admitted.Between(char.MinValue, char.MaxValue)
            : name == WellKnownTypes.Boolean.FullyQualifiedName ? Admitted.Between(0, 1)
            : null;
    }
}