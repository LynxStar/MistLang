using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal sealed class EmittedArgument(Expression value, TypeInterner interner)
{
    public static IReadOnlyList<EmittedArgument> Describe(IReadOnlyList<Expression> arguments, TypeInterner interner)
    {
        return [.. arguments.Select(argument => new EmittedArgument(argument, interner))];
    }

    public bool Contains<T>() where T : Expression
    {
        return value is T || Parts(value.Type).Any(part => part.Argument.Contains<T>());
    }

    public ConversionEvidence To(IMistType target)
    {
        if(Assignability.Boxing(value.Type, target, interner) is not null)
        {
            return ConversionEvidence.Impossible(ConversionReason.Boxing);
        }

        if(FlagsConstruction.IsCombination(value, target, interner))
        {
            return ConversionEvidence.Impossible(ConversionReason.FlagsCombination);
        }

        var parts = ConversionEvidence.Weakest(Parts(target).Select(part => part.Argument.To(part.Target)));
        if(Assignability.Judge(value, target, interner) is null)
        {
            return parts.IsProven ? ConversionEvidence.Proven(ConversionReason.Assignable) : parts;
        }

        if(ConversionClassifier.Normalized(target, interner) is ConstructedType written && EmittedType.NullableValue(written) is { } held)
        {
            var inner = To(held);
            return inner.CanPass ? ConversionEvidence.Possible(ConversionReason.Nullable) : inner;
        }

        if(value is LambdaExpression && ContextualLambdaTarget.IsGeneralUnion(target, interner))
        {
            return ConversionEvidence.Impossible(ConversionReason.LambdaUnion);
        }

        if(!parts.CanPass)
        {
            return parts;
        }

        return ConvertsByParts(target)
            ? ConversionEvidence.Possible(ConversionReason.Parts)
            : EmittedConversion.BeyondMist(value, target, interner);
    }

    public ConversionEvidence ToPresentValue(IMistType held)
    {
        if(IntegralConstant.IsIntegral(held) && IntegralConstant.Fold(value) is { } constant && !IntegralConstant.Fits(constant, held))
        {
            return ConversionEvidence.Impossible(ConversionReason.OutOfRange);
        }

        return OptionalUnion.InnerType(ConversionRelation.Unrefined(value.Type)) is { } present
            && EmittedType.IsValue(present) && !EmittedType.IsDynamic(value, interner)
                ? ConversionEvidence.Impossible(ConversionReason.MayBeAbsent)
                : To(held);
    }

    public ConversionEvidence StandardTo(IMistType target, Func<IFunctionType, bool> accepts)
    {
        if(target is IFunctionType function && value is LambdaExpression or MethodGroupExpression)
        {
            var shape = interner.GetOrCreateFunctionType(
                [.. function.ParameterTypes.Select(taken => EmittedType.IsRoot(taken) ? UnknownType.Instance : taken)], function.ReturnType);

            return ConversionEvidence.PossibleIf(ConversionReason.Callable,
                accepts(shape) && (value is not LambdaExpression lambda || !OptionalUnion.IsVoid(function.ReturnType)
                    || OptionalUnion.IsVoid(ResultType(lambda, ((IFunctionType)lambda.Type).ReturnType)) || IsStatement(lambda.Result)));
        }

        if(SpannedElement(value.Type) is { } element && SpanElement(target) is { } spanned)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Span, element == spanned.FullyQualifiedName);
        }

        return StandardConversion.Check(value.Type, target, interner);
    }

    public bool IsExact(IMistType target)
    {
        if(EmittedConversion.SameTarget(value.Type, target, interner))
        {
            return true;
        }

        if(value is TupleLiteralExpression tuple)
        {
            return EmittedType.Slots(tuple, target, interner) is { } slots
                && tuple.Elements.Zip(slots).All(pair => new EmittedArgument(pair.First, interner).IsExact(pair.Second));
        }

        if(value is not LambdaExpression { Type: IFunctionType natural } lambda
            || ContextualLambdaTarget.Of(target, interner) is not { } shape
            || OptionalUnion.IsVoid(shape.ReturnType))
        {
            return false;
        }

        var result = ResultType(lambda, shape.ReturnType);
        return EmittedConversion.SameTarget(natural.ReturnType, shape.ReturnType, interner)
            || (lambda.IsAsync && TaskResult.Of(natural.ReturnType) is { } awaited && EmittedConversion.SameTarget(awaited, result, interner))
            || (lambda.Result is { } body && new EmittedArgument(body, interner).IsExact(result));
    }

    private bool ConvertsByParts(IMistType target)
    {
        return value switch
        {
            SwitchExpression selection => selection.Arms.All(arm => new EmittedArgument(arm.Result, interner).To(target).CanPass),
            TupleLiteralExpression tuple => ConversionClassifier.Normalized(target, interner) is UnionType union
                ? union.Constituents.Any(part => To(part).CanPass)
                : EmittedType.Slots(tuple, target, interner) is not null,
            LambdaExpression { Type: IFunctionType natural } lambda => ContextualLambdaTarget.Of(target, interner) is { } shape
                && EmittedConversion.SameTargets(natural.ParameterTypes, shape.ParameterTypes, interner)
                && ResultsReach(lambda, shape.ReturnType),
            _ => false,
        };
    }

    private bool ResultsReach(LambdaExpression lambda, IMistType target)
    {
        if(OptionalUnion.IsVoid(target))
        {
            return IsStatement(lambda.Result);
        }

        var result = ResultType(lambda, target);
        var values = lambda.Body is { } body ? LambdaBinder.Returns(body).Select(returned => returned.Value) : [lambda.Result];

        return values.OfType<Expression>().All(part => new EmittedArgument(part, interner).To(result).CanPass
            && (ResultTypes.Of(result) is null || ResultTypes.Of(part.Type) is not null));
    }

    private IEnumerable<(EmittedArgument Argument, IMistType Target)> Parts(IMistType target)
    {
        return value switch
        {
            TupleLiteralExpression tuple => EmittedType.Slots(tuple, target, interner) is { } slots
                ? tuple.Elements.Zip(slots, (element, slot) => (new EmittedArgument(element, interner), slot)) : [],
            LambdaExpression { Body: { } body } => LambdaBinder.Returns(body).SelectMany(targets),
            LambdaExpression or ArrayLiteralExpression or FlagsLiteralExpression or SwitchExpression or CoalesceExpression => targets(value),
            _ => [],
        };

        IEnumerable<(EmittedArgument, IMistType)> targets(object node)
        {
            return ValueTargets.Of(node, interner).Where(pair => pair.Value is not null).Select(pair => (new EmittedArgument(pair.Value!, interner), pair.To));
        }
    }

    private static bool IsStatement(Expression? result)
    {
        return result is InvocationExpression or NewExpression or AssignmentExpression or CompoundAssignmentExpression;
    }

    private static IMistType ResultType(LambdaExpression lambda, IMistType target)
    {
        return lambda.IsAsync ? TaskResult.Of(target) ?? target : target;
    }

    private static string? SpannedElement(IMistType written)
    {
        var type = EmittedType.Stored(written, interner: null);
        return type.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName
            ? WellKnownTypes.Char.FullyQualifiedName
            : (SpanElement(type) ?? Indexability.ArrayElement(type))?.FullyQualifiedName;
    }

    private static IMistType? SpanElement(IMistType type)
    {
        return type is ConstructedType { Definition: var definition, TypeArguments: [var element, ..] } && RunTimeClosings.IsSpan(definition) ? element : null;
    }
}