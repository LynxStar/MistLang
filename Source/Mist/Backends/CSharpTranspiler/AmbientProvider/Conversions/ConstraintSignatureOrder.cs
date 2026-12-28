using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal enum TargetPreference
{
    Neither,
    Left,
    Right,
    Unproven,
}

/// <summary>
/// Which of several constructor constraints takes a call's arguments better. <see cref="OverloadResolution"/> is
/// not asked because C# makes the final choice among the emitted constraints, so this order has to be C#'s:
/// a signed target beats an unsigned one here, where an ordinary Mist call ties them.
/// </summary>
internal static class ConstraintSignatureOrder
{
    public static IReadOnlyList<IMistType>? Best(
        List<IReadOnlyList<IMistType>> signatures, IReadOnlyList<IEmittedArgument> arguments, TypeInterner interner)
    {
        return signatures.Find(signature => signatures.TrueForAll(other =>
            Beats(signature, other, arguments, interner) == ConversionCertainty.Proven));
    }

    /// <summary>
    /// False only where C# is known to find no best signature or a different one, so a conversion between two
    /// targets that Mist cannot prove leaves this true.
    /// </summary>
    public static bool MayBeBest(
        IReadOnlyList<IMistType> signature, List<IReadOnlyList<IMistType>> others, IReadOnlyList<IEmittedArgument> arguments, TypeInterner interner)
    {
        return others.TrueForAll(other => Beats(signature, other, arguments, interner) != ConversionCertainty.Impossible);
    }

    private static ConversionCertainty Beats(
        IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, IReadOnlyList<IEmittedArgument> arguments, TypeInterner interner)
    {
        if(EmittedConversion.SameTargets(left, right, interner))
        {
            return ConversionCertainty.Proven;
        }

        var result = ConversionCertainty.Impossible;
        for(var i = 0; i < arguments.Count; i++)
        {
            switch(Compare(arguments[i], left[i], right[i], interner))
            {
                case TargetPreference.Right:
                    return ConversionCertainty.Impossible;
                case TargetPreference.Unproven:
                    result = ConversionCertainty.Possible;
                    break;
                case TargetPreference.Left when result != ConversionCertainty.Possible:
                    result = ConversionCertainty.Proven;
                    break;
            }
        }

        return result;
    }

    private static TargetPreference Compare(IEmittedArgument argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var leftIsExact = argument.IsExact(left);

        return leftIsExact != argument.IsExact(right)
            ? leftIsExact ? TargetPreference.Left : TargetPreference.Right
            : Compare(left, right, interner);
    }

    private static TargetPreference Compare(IMistType left, IMistType right, TypeInterner interner)
    {
        if(OptionalUnion.IsVoid(left) || OptionalUnion.IsVoid(right))
        {
            return Prefer(!OptionalUnion.IsVoid(left), !OptionalUnion.IsVoid(right));
        }

        if(EmittedType.IsSame(left, right, interner))
        {
            return TargetPreference.Neither;
        }

        var forward = EmittedConversion.BetweenTargets(left, right, interner);
        var reverse = EmittedConversion.BetweenTargets(right, left, interner);
        if(forward.IsProven || reverse.IsProven)
        {
            return Prefer(forward.IsProven, reverse.IsProven);
        }

        if(TaskResult.Of(left) is { } leftResult && TaskResult.Of(right) is { } rightResult)
        {
            return Compare(leftResult, rightResult, interner);
        }

        if(ContextualLambdaTarget.Of(left, interner) is { } leftShape && ContextualLambdaTarget.Of(right, interner) is { } rightShape)
        {
            return EmittedConversion.SameTargets(leftShape.ParameterTypes, rightShape.ParameterTypes, interner)
                ? Compare(leftShape.ReturnType, rightShape.ReturnType, interner)
                : TargetPreference.Neither;
        }

        return forward.CanPass || reverse.CanPass
            ? TargetPreference.Unproven
            : Prefer(IsSigned(left, interner) && IsUnsigned(right, interner), IsSigned(right, interner) && IsUnsigned(left, interner));
    }

    private static TargetPreference Prefer(bool left, bool right)
    {
        return left == right ? TargetPreference.Neither : left ? TargetPreference.Left : TargetPreference.Right;
    }

    private static bool IsSigned(IMistType type, TypeInterner interner)
    {
        return IsOneOf(type, interner, WellKnownTypes.SByte, WellKnownTypes.Int16, WellKnownTypes.Int32, WellKnownTypes.Int64);
    }

    private static bool IsUnsigned(IMistType type, TypeInterner interner)
    {
        return IsOneOf(type, interner, WellKnownTypes.Byte, WellKnownTypes.UInt16, WellKnownTypes.UInt32, WellKnownTypes.UInt64);
    }

    private static bool IsOneOf(IMistType type, TypeInterner interner, params WellKnownType[] candidates)
    {
        type = plain(type);
        type = plain(EmittedType.NullableValue(type) ?? type);

        return candidates.Any(candidate => candidate.FullyQualifiedName == type.FullyQualifiedName);

        IMistType plain(IMistType written)
        {
            return ConversionRelation.Unrefined(ConversionClassifier.Normalized(written, interner));
        }
    }
}