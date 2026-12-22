using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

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
        return signatures.Find(signature => signatures.TrueForAll(other => signature.Zip(other).All(pair => IsSame(pair.First, pair.Second, interner))
            || Beats(signature, other, arguments, interner)));
    }

    private static bool Beats(
        IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right, IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        var comparisons = arguments.Select((argument, i) => Compare(argument, left[i], right[i], interner)).ToList();

        return comparisons.Contains(-1) && !comparisons.Contains(1);
    }

    private static int Compare(Expression argument, IMistType left, IMistType right, TypeInterner interner)
    {
        var leftIsExact = IsExact(argument, left, interner);

        if(leftIsExact != IsExact(argument, right, interner))
        {
            return leftIsExact ? -1 : 1;
        }

        return IsBetterTarget(left, right, interner) ? -1 : IsBetterTarget(right, left, interner) ? 1 : 0;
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

    private static bool IsBetterTarget(IMistType left, IMistType right, TypeInterner interner)
    {
        if(OptionalUnion.IsVoid(left) || OptionalUnion.IsVoid(right))
        {
            return !OptionalUnion.IsVoid(left);
        }

        var reaches = Reaches(left, right, interner);

        if(reaches || Reaches(right, left, interner))
        {
            return reaches && !Reaches(right, left, interner);
        }

        if(TaskResult.Of(left) is { } leftResult && TaskResult.Of(right) is { } rightResult)
        {
            return IsBetterTarget(leftResult, rightResult, interner);
        }

        if(ContextualLambdaTarget.Of(left, interner) is { } leftShape && ContextualLambdaTarget.Of(right, interner) is { } rightShape)
        {
            return leftShape.ParameterTypes.Count == rightShape.ParameterTypes.Count
                && leftShape.ParameterTypes.Zip(rightShape.ParameterTypes).All(pair => IsSame(pair.First, pair.Second, interner))
                && IsBetterTarget(leftShape.ReturnType, rightShape.ReturnType, interner);
        }

        return IsSigned(left) && IsUnsigned(right);
    }

    private static bool IsSame(IMistType left, IMistType right, TypeInterner interner)
    {
        return Reaches(left, right, interner) && Reaches(right, left, interner);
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

    private static bool IsSigned(IMistType type)
    {
        return IsOneOf(type, WellKnownTypes.SByte, WellKnownTypes.Int16, WellKnownTypes.Int32, WellKnownTypes.Int64);
    }

    private static bool IsUnsigned(IMistType type)
    {
        return IsOneOf(type, WellKnownTypes.Byte, WellKnownTypes.UInt16, WellKnownTypes.UInt32, WellKnownTypes.UInt64);
    }

    private static bool IsOneOf(IMistType type, params WellKnownType[] candidates)
    {
        return candidates.Any(candidate => candidate.FullyQualifiedName == type.FullyQualifiedName);
    }
}