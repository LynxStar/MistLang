using System.Numerics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

/// <summary>
/// The values a refinement of <c>ulong</c> holds. <see cref="Admitted"/> ends at the largest <c>long</c>, where a bound
/// there and no bound read alike, so every value is moved down by 2^63 on the way in and back up on the way out:
/// that keeps their order and loses none.
/// </summary>
internal static class PackedUnsigned
{
    private static readonly Int128 Shift = (Int128)1 << 63;

    private static readonly ValueAlgebra<Admitted> Sets = new(
        Admitted.Everything, Admitted.Nothing,
        (left, right) => left.And(right), (left, right) => left.Or(right), values => values.Not(),
        (values, other) => values.IsSubsetOf(other),
        (pattern, sets) => pattern switch
        {
            ComparisonPattern { Kind: var kind, Bound: var bound } => Compared(kind, bound),
            TypeTestPattern { Refinement: { } refinement } => sets.Read(refinement),
            TypeTestPattern { NarrowedType: var narrowed } => Values(narrowed),
            _ => null,
        });

    public static IReadOnlyList<(BigInteger Low, BigInteger High)>? Ranges(IMistType type)
    {
        return Values(type) is { } values ? values.Intervals.Select(interval => ((BigInteger)(interval.Low + Shift), (BigInteger)(interval.High + Shift))).ToArray() : null;
    }

    private static Admitted? Values(IMistType type)
    {
        return type switch
        {
            RefinedType { Predicate: { } predicate } refined => Sets.Read(predicate) is { } own && Values(refined.BaseType) is { } beneath ? own.And(beneath) : null,
            RefinedType => null,
            TypeAlias { AliasedType: { } aliased } => Values(aliased),
            _ => Admitted.Everything,
        };
    }

    private static Admitted? Compared(ComparisonKind kind, Expression bound)
    {
        if(IntegralConstant.Fold(bound) is not { } constant)
        {
            return null;
        }

        if(constant < ulong.MinValue)
        {
            return kind is ComparisonKind.GreaterThan or ComparisonKind.GreaterThanOrEqual ? Admitted.Everything : Admitted.Nothing;
        }

        if(constant > ulong.MaxValue)
        {
            return kind is ComparisonKind.LessThan or ComparisonKind.LessThanOrEqual ? Admitted.Everything : Admitted.Nothing;
        }

        return Requirement.Interval(kind, (long)(constant - Shift));
    }
}