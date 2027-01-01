using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;

internal sealed class EmittedArgument(Expression value, TypeInterner interner) : IEmittedArgument
{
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
        if(!parts.IsProven)
        {
            return parts;
        }

        if(Assignability.Judge(value, target, interner) is null)
        {
            return ConversionEvidence.Proven(!ConversionRelation.IsIdentity(value.Type, target) && ConversionRelation.WidensToUnknownArguments(value.Type, target)
                ? ConversionReason.UnknownTypeRequirement8 : ConversionReason.Assignable);
        }

        if(value is LambdaExpression && ContextualLambdaTarget.IsGeneralUnion(target, interner))
        {
            return ConversionEvidence.Impossible(ConversionReason.LambdaUnion);
        }

        if(value is SwitchExpression { Arms.Count: > 0 } selection)
        {
            return ConversionEvidence.Weakest(selection.Arms.Select(arm => new EmittedArgument(arm.Result, interner).To(target)));
        }

        if(value is TupleLiteralExpression literal && ConversionClassifier.Normalized(target, interner) is ITupleType tuple
            && EmittedType.Slots(literal, tuple, interner) is not null)
        {
            return parts;
        }

        return EmittedConversion.BeyondMist(value, target, interner);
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

            return accepts(shape) && (value is not LambdaExpression lambda || !OptionalUnion.IsVoid(function.ReturnType)
                    || OptionalUnion.IsVoid(TaskResult.Yielded(((IFunctionType)lambda.Type).ReturnType, lambda.IsAsync)) || IsStatement(lambda.Result))
                ? ConversionEvidence.Proven(ConversionReason.MethodOverloadingRequirement3_13)
                : ConversionEvidence.Impossible(ConversionReason.Callable);
        }

        if(SpannedElement(value.Type) is { } element && SpanElement(target) is { } spanned)
        {
            return ConversionEvidence.PossibleIf(ConversionReason.Span, element == spanned.FullyQualifiedName);
        }

        var standard = StandardConversion.Check(value.Type, target, interner);
        return standard is { IsProven: true, Reason: ConversionReason.Numeric } ? To(target) : standard;
    }

    private IEnumerable<(EmittedArgument Argument, IMistType Target)> Parts(IMistType target)
    {
        return value switch
        {
            TupleLiteralExpression tuple => EmittedType.Slots(tuple, target, interner) is { } slots
                ? tuple.Elements.Zip(slots, (element, slot) => (new EmittedArgument(element, interner), slot)) : [],
            LambdaExpression { Body: { } body } => LambdaBinder.Returns(body).SelectMany(returned => ValueTargets.Of(returned, interner))
                .Where(pair => pair.Value is not null).Select(pair => (new EmittedArgument(pair.Value!, interner), pair.To)),
            _ => ValueDestination.Of(value)
                .Where(part => part.Kind is DestinationKind.LambdaResult or DestinationKind.ArrayElement or DestinationKind.FlagElement
                    or DestinationKind.SwitchArm or DestinationKind.CoalesceRight)
                .Select(part => (new EmittedArgument(part.Value, interner), ValueTargets.ConversionType(part))),
        };
    }

    private static bool IsStatement(Expression? result)
    {
        return result is InvocationExpression or NewExpression or AssignmentExpression or CompoundAssignmentExpression;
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
        return type is ConstructedType { Definition: var definition, TypeArguments: [var element, ..] } && WellKnownTypes.IsSpan(definition) ? element : null;
    }
}