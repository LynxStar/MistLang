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
        return Best(from, to, interner, integerConstant, null, default);
    }

    public static IReadOnlyList<ConversionFunction> Best(
        Expression operand, IMistType to, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        return Best(operand.Type, to, interner, ConstantConversion.IntegerConstant(operand),
            operand as TupleLiteralExpression, trials);
    }

    private static IReadOnlyList<ConversionFunction> Best(
        IMistType from, IMistType to, TypeInterner? interner, Int128? integerConstant, TupleLiteralExpression? tuple,
        TupleArgumentConversion.Trials trials)
    {
        if(ConversionClassifier.IsFree(from, to, interner))
        {
            return [];
        }

        from = ConversionClassifier.Normalized(from, interner);
        to = ConversionClassifier.Normalized(to, interner);

        var reaching = Reaching(from, to, interner, implicitOnly: false);

        if((PackedStorage.IsPacked(from) && IntegralConstant.IsIntegral(PackedStorage.Unwrap(to)))
            || (PackedStorage.IsPacked(to) && IntegralConstant.IsIntegral(PackedStorage.Unwrap(from))))
        {
            reaching = reaching.FindAll(function => ReachesAsArgument(from, function.Parameter, interner, integerConstant));
        }

        if(reaching.Count < 2)
        {
            return reaching;
        }

        return Ranked(from, to, reaching.FindAll(function =>
            ReachesAsArgument(from, function.Parameter, interner, integerConstant)
            || (tuple is not null && interner is not null
                && TupleArgumentConversion.Accepts(tuple, function.Parameter, interner, trials))),
            tuple, interner, trials.Lambdas);
    }

    public static bool ReachesAsArgument(IMistType from, IMistType parameter, TypeInterner? interner, Int128? integerConstant = null)
    {
        return ConversionClassifier.IsImplicit(from, parameter, interner)
            || (integerConstant is { } constant && ConstantConversion.Fits(constant, from, parameter))
            || Implicit(from, parameter, interner, integerConstant).Count > 0;
    }

    public static IReadOnlyList<ConversionFunction> Implicit(IMistType from, IMistType to, TypeInterner? interner, Int128? integerConstant = null)
    {
        return Implicit(from, to, interner, integerConstant, null, intrinsicOnly: false, default);
    }

    public static IReadOnlyList<ConversionFunction> Implicit(
        Expression operand, IMistType to, TypeInterner interner, bool intrinsicOnly = false, TupleArgumentConversion.Trials trials = default)
    {
        return Implicit(operand.Type, to, interner, ConstantConversion.IntegerConstant(operand),
            operand as TupleLiteralExpression, intrinsicOnly, trials);
    }

    private static IReadOnlyList<ConversionFunction> Implicit(
        IMistType from, IMistType to, TypeInterner? interner, Int128? integerConstant, TupleLiteralExpression? tuple,
        bool intrinsicOnly, TupleArgumentConversion.Trials trials)
    {
        if(ConversionClassifier.IsFree(from, to, interner)
            || (integerConstant is { } constant && ConstantConversion.Fits(constant, from, to)))
        {
            return [];
        }

        from = ConversionClassifier.Normalized(from, interner);
        to = ConversionClassifier.Normalized(to, interner);

        return Ranked(from, to, Reaching(from, to, interner, implicitOnly: true, intrinsicOnly).FindAll(function =>
            IsLossless(from, function.Parameter, interner) || Fits(integerConstant, from, function)
            || (tuple is not null && interner is not null && LosslessTupleTarget(tuple, function.Parameter, interner, trials) is not null)),
            tuple, interner, trials.Lambdas);
    }

    internal static IMistType? LosslessTupleTarget(
        TupleLiteralExpression tuple, IMistType to, TypeInterner interner, TupleArgumentConversion.Trials trials = default)
    {
        return TupleArgumentConversion.Target(tuple, to, interner, trials, (element, slot) =>
            IsLossless(element.Type, slot, interner) || ConstantConversion.Fits(element, slot));
    }

    internal static bool HasImplicitTupleParameter(IMistType target, int arity, TypeInterner interner)
    {
        return ConversionRelation.DeclaredOn(ConversionClassifier.Normalized(target, interner)).Any(function =>
            function.Operator.IsImplicit && TupleLiteralConversion.HasSlots(arity, function.Parameter, interner));
    }

    private static List<ConversionFunction> Reaching(
        IMistType from, IMistType to, TypeInterner? interner, bool implicitOnly, bool intrinsicOnly = false)
    {
        return ConversionRelation.DeclaredOn(from)
            .Concat(ConversionRelation.DeclaredOn(to))
            .DistinctBy(function => (function.Operator, function.Parameter.FullyQualifiedName, function.Result.FullyQualifiedName))
            .Where(function => (function.Operator.IsImplicit || !implicitOnly)
                && (function.Operator.Modifiers.IsIntrinsic || !intrinsicOnly) && IsLossless(function.Result, to, interner))
            .ToList();
    }

    private static bool IsLossless(IMistType from, IMistType to, TypeInterner? interner)
    {
        return ConversionClassifier.IsFree(from, to, interner)
            || ConversionRelation.DeclaredOn(from).Concat(ConversionRelation.DeclaredOn(to)).Any(
                function => function.Operator is { IsImplicit: true, Modifiers.IsIntrinsic: true }
                    && ConversionClassifier.IsFree(from, function.Parameter, interner)
                    && ConversionClassifier.IsFree(function.Result, to, interner));
    }

    private static bool Fits(Int128? integerConstant, IMistType from, ConversionFunction function)
    {
        return integerConstant is { } constant && ConstantConversion.Fits(constant, from, function.Parameter);
    }

    private static List<ConversionFunction> Ranked(
        IMistType from, IMistType to, List<ConversionFunction> applicable, TupleLiteralExpression? tuple,
        TypeInterner? interner, ILambdaTrials? lambdas = null)
    {
        var exact = applicable.FindAll(function => ConversionRelation.IsIdentity(function.Result, to));
        var candidates = exact.Count > 0 ? exact : applicable;

        return candidates.FindAll(candidate => !candidates.Any(other =>
            (tuple is not null && interner is not null
                ? TupleLiteralConversion.Compare(tuple, other.Parameter, candidate.Parameter, interner, lambdas)
                : OverloadResolution.CompareConversions(from, other.Parameter, candidate.Parameter)) < 0));
    }
}