using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A cast is sugar for calling a conversion function (cast-operators spec, Requirement 8), so this is
/// overload resolution with the operand as the only argument: it reaches a parameter as any argument does,
/// which admits one user-declared implicit operator of its own, and two equally good candidates are an
/// ambiguity, never a choice. A lone candidate is returned unjudged, as a call's is, leaving its argument to
/// the rule that judges arguments. A candidate answering exactly the written type is that type's own
/// conversion and outranks one whose result only widens into it, so <c>(long)counter</c> picks a
/// <c>long</c> operator over an <c>int</c> one. A cast the operand already satisfies losslessly calls
/// nothing (Requirement 8.8).
/// <see cref="Implicit"/> is the same call written invisibly (Requirement 7): implicit operators only, every
/// candidate judged, and an operand reaching the parameter losslessly, being the one user-declared conversion
/// its value may pass through. Lossless admits one of Standard's intrinsic implicit conversions between free
/// steps, since the cast-operators glossary counts those as changing no data even where, as Regex to String,
/// no containment holds.
/// </summary>
internal static class CastOperatorSelection
{
    public static IReadOnlyList<ConversionFunction> Best(IMistType from, IMistType to, TypeInterner? interner, Int128? integerConstant = null)
    {
        return Explicit(from, to, new CastSite(interner, integerConstant), null);
    }

    public static IReadOnlyList<ConversionFunction> Best(
        Expression operand, IMistType to, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        return Explicit(operand.Type, to, new CastSite(interner, ConstantConversion.IntegerConstant(operand)),
            CastTuple.Of(operand, interner, trials));
    }

    public static bool ReachesAsArgument(IMistType from, IMistType parameter, TypeInterner? interner, Int128? integerConstant = null)
    {
        return CastCandidates.ReachesAsArgument(from, parameter, new CastSite(interner, integerConstant));
    }

    public static IReadOnlyList<ConversionFunction> Implicit(IMistType from, IMistType to, TypeInterner? interner, Int128? integerConstant = null)
    {
        return Implicit(from, to, intrinsicOnly: false, new CastSite(interner, integerConstant), null);
    }

    public static IReadOnlyList<ConversionFunction> Implicit(
        Expression operand, IMistType to, TypeInterner interner, bool intrinsicOnly = false, TupleArgumentConversion.Trials trials = default)
    {
        return Implicit(operand.Type, to, intrinsicOnly, new CastSite(interner, ConstantConversion.IntegerConstant(operand)),
            CastTuple.Of(operand, interner, trials));
    }

    internal static IMistType? LosslessTupleTarget(
        TupleLiteralExpression tuple, IMistType to, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        var site = new CastSite(interner, null);
        return TupleArgumentConversion.Target(tuple, to, interner, trials, (element, slot) =>
            CastCandidates.IsLossless(element.Type, slot, site) || ConstantConversion.Fits(element, slot));
    }

    internal static bool HasImplicitTupleParameter(IMistType target, int arity, TypeInterner interner)
    {
        return CastCandidates.HasImplicitParameter(target, new CastSite(interner, null),
            parameter => TupleLiteralConversion.HasSlots(arity, parameter, interner));
    }

    private static IReadOnlyList<ConversionFunction> Explicit(IMistType from, IMistType to, CastSite site, CastTuple? tuple)
    {
        return Functions(CastCandidates.Explicit(from, to, site, tuple));
    }

    private static IReadOnlyList<ConversionFunction> Implicit(
        IMistType from, IMistType to, bool intrinsicOnly, CastSite site, CastTuple? tuple)
    {
        return Functions(CastCandidates.Implicit(from, to, intrinsicOnly, site, tuple));
    }

    private static IReadOnlyList<ConversionFunction> Functions(List<ICastCandidate> selected)
    {
        return selected.Count == 0 ? [] : selected.ConvertAll(candidate => (ConversionFunction)candidate);
    }

    private sealed class CastSite(TypeInterner? interner, Int128? integerConstant) : ICastSite
    {
        public IRankingRelations Relations => RankingRelations.Instance;

        public IEnumerable<ICastCandidate> DeclaredOn(IMistType owner)
        {
            return ConversionRelation.DeclaredOn(owner);
        }

        public IMistType Normalized(IMistType written)
        {
            return ConversionClassifier.Normalized(written, interner);
        }

        public bool IsFree(IMistType source, IMistType target)
        {
            return ConversionClassifier.IsFree(source, target, interner);
        }

        public bool IsImplicit(IMistType source, IMistType target)
        {
            return ConversionClassifier.IsImplicit(source, target, interner);
        }

        public bool ConstantFits(IMistType source, IMistType target)
        {
            return integerConstant is { } constant && ConstantConversion.Fits(constant, source, target);
        }

        public bool IsPacked(IMistType written)
        {
            return PackedStorage.IsPacked(written);
        }

        public bool IsIntegral(IMistType written)
        {
            return IntegralConstant.IsIntegral(PackedStorage.Unwrap(written));
        }
    }

    private sealed class CastTuple(TupleLiteralExpression tuple, TypeInterner interner, TupleArgumentConversion.Trials trials) : ICastTuple
    {
        public static CastTuple? Of(Expression operand, TypeInterner interner, TupleArgumentConversion.Trials trials)
        {
            return operand is TupleLiteralExpression tuple ? new CastTuple(tuple, interner, trials) : null;
        }

        public bool Accepts(IMistType parameter)
        {
            return TupleArgumentConversion.Accepts(tuple, parameter, interner, trials);
        }

        public bool AcceptsLosslessly(IMistType parameter)
        {
            return LosslessTupleTarget(tuple, parameter, interner, trials) is not null;
        }

        public int Compare(IMistType left, IMistType right)
        {
            return TupleLiteralConversion.Compare(tuple, left, right, interner, trials.Lambdas);
        }
    }
}