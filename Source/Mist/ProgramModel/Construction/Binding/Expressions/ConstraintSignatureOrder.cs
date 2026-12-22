using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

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
        List<IReadOnlyList<IMistType>> signatures, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return signatures.Find(signature => signatures.TrueForAll(other => Repeats(signature, other, interner)
            || (Compare(signature, other, arguments, interner) is var comparison
                && comparison.Contains(TargetPreference.Left)
                && !comparison.Contains(TargetPreference.Right)
                && !comparison.Contains(TargetPreference.Unproven))));
    }

    /// <summary>
    /// False only where C# is known to find no best signature or a different one, so a conversion between two
    /// targets that Mist cannot prove leaves this true.
    /// </summary>
    public static bool MayBeBest(
        IReadOnlyList<IMistType> signature, List<IReadOnlyList<IMistType>> others, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return others.TrueForAll(other => Repeats(signature, other, interner)
            || (Compare(signature, other, arguments, interner) is var comparison
                && !comparison.Contains(TargetPreference.Right)
                && (comparison.Contains(TargetPreference.Left) || comparison.Contains(TargetPreference.Unproven))));
    }

    public static bool IsSame(IMistType left, IMistType right, TypeInterner interner)
    {
        return EmittedType.IsSame(left, right, interner) || (Reaches(left, right, interner) && Reaches(right, left, interner));
    }

    private static bool Repeats(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, TypeInterner interner)
    {
        return left.Zip(right).All(pair => IsSame(pair.First, pair.Second, interner));
    }

    private static List<TargetPreference> Compare(
        IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return [.. arguments.Select((argument, i) => Compare(argument, left[i], right[i], interner))];
    }

    private static TargetPreference Compare(Expression argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var leftIsExact = IsExact(argument, left, interner);

        return leftIsExact != IsExact(argument, right, interner)
            ? leftIsExact ? TargetPreference.Left : TargetPreference.Right
            : Compare(left, right, interner);
    }

    private static bool IsExact(Expression value, IMistType target, TypeInterner interner)
    {
        if(IsSame(value.Type, target, interner))
        {
            return true;
        }

        if(value is TupleLiteralExpression tuple)
        {
            return TupleLiteralConversion.Slots(tuple, target, interner) is { } slots
                && tuple.Elements.Zip(slots).All(pair => IsExact(pair.First, pair.Second, interner));
        }

        if(value is not LambdaExpression { Type: IFunctionType natural } lambda
            || ContextualLambdaTarget.Of(target, interner) is not { } shape
            || OptionalUnion.IsVoid(shape.ReturnType))
        {
            return false;
        }

        var result = lambda.IsAsync ? TaskResult.Of(shape.ReturnType) ?? shape.ReturnType : shape.ReturnType;

        return IsSame(natural.ReturnType, shape.ReturnType, interner)
            || (lambda.IsAsync && TaskResult.Of(natural.ReturnType) is { } awaited && IsSame(awaited, result, interner))
            || (lambda.Result is { } body && IsExact(body, result, interner));
    }

    private static TargetPreference Compare(IMistType left, IMistType right, TypeInterner interner)
    {
        if(OptionalUnion.IsVoid(left) || OptionalUnion.IsVoid(right))
        {
            return Prefer(!OptionalUnion.IsVoid(left), !OptionalUnion.IsVoid(right));
        }

        if(IsSame(left, right, interner))
        {
            return TargetPreference.Neither;
        }

        var (leftReaches, rightReaches) = (Reaches(left, right, interner), Reaches(right, left, interner));

        if(leftReaches || rightReaches)
        {
            return Prefer(leftReaches, rightReaches);
        }

        if(TaskResult.Of(left) is { } leftResult && TaskResult.Of(right) is { } rightResult)
        {
            return Compare(leftResult, rightResult, interner);
        }

        if(ContextualLambdaTarget.Of(left, interner) is { } leftShape && ContextualLambdaTarget.Of(right, interner) is { } rightShape)
        {
            return leftShape.ParameterTypes.Count == rightShape.ParameterTypes.Count
                && leftShape.ParameterTypes.Zip(rightShape.ParameterTypes).All(pair => IsSame(pair.First, pair.Second, interner))
                    ? Compare(leftShape.ReturnType, rightShape.ReturnType, interner)
                    : TargetPreference.Neither;
        }

        return UnprovenConversion.MayExist(left, right, interner) || UnprovenConversion.MayExist(right, left, interner)
            ? TargetPreference.Unproven
            : Prefer(IsSigned(left, interner) && IsUnsigned(right, interner), IsSigned(right, interner) && IsUnsigned(left, interner));
    }

    private static TargetPreference Prefer(bool left, bool right)
    {
        return left == right ? TargetPreference.Neither : left ? TargetPreference.Left : TargetPreference.Right;
    }

    private static bool Reaches(IMistType from, IMistType to, TypeInterner interner)
    {
        from = ConversionRelation.Unrefined(ConversionClassifier.Normalized(from, interner));
        to = ConversionRelation.Unrefined(ConversionClassifier.Normalized(to, interner));

        return ConversionClassifier.IsImplicit(from, to, interner)
            || (LiteralBinder.ArrayElementType(from) is { } fromElement && LiteralBinder.ArrayElementType(to) is { } toElement
                && Reaches(fromElement, toElement, interner))
            || (from is ITupleType fromTuple && to is ITupleType toTuple
                && fromTuple.ElementTypes.Count == toTuple.ElementTypes.Count
                && fromTuple.ElementTypes.Zip(toTuple.ElementTypes).All(pair => Reaches(pair.First, pair.Second, interner)));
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
        type = plain(OptionalUnion.InnerType(type) ?? type);

        return candidates.Any(candidate => candidate.FullyQualifiedName == type.FullyQualifiedName);

        IMistType plain(IMistType written)
        {
            return ConversionRelation.Unrefined(ConversionClassifier.Normalized(written, interner));
        }
    }
}