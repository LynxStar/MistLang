using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Judges a construction of an intrinsic that declares no constructor against <see cref="ConcreteType.RuntimeConstructors"/>.
/// The arguments were bound with no slot in view and are emitted as they are, so C# converts them and an argument it takes
/// where <see cref="ConversionRelation"/> declines is no ground to refuse: a function value by variance, a lambda by
/// its body, and text, an array or a span as a span of its element.
/// </summary>
internal static class RuntimeConstructorJudgment
{
    public static OverloadChoice<Constructor>? Refusal(
        IMistType type,
        ConcreteType definition,
        IReadOnlyList<Expression> arguments,
        IReadOnlyList<bool> argumentIsRef,
        ArgumentListNode? written,
        Storm.Runtime.SyntaxNode node,
        BindingContext ctx,
        BuilderContext context)
    {
        if(arguments.Count == 0 || type is Newtype or ConstructedType { Definition: Newtype }
            || definition.RuntimeConstructors?.Value is not { Count: > 0 } runtime)
        {
            return null;
        }

        var constructed = type as ConstructedType;
        var (_, choice) = ExpressionBinder.ChooseConstructor(runtime, arguments, argumentIsRef, constructed, written, ctx, context, judgesLone: true);

        if((!choice.NoArityMatch && choice.Unresolvable.Count == 0) || choice.Unresolvable.Any(mayTake))
        {
            return null;
        }

        choice.FailureExpression = OverloadFailure.Retain(
            choice, runtime, arguments,
            $"constructor '{MistType.StripArity(definition.Name)}'", node, context.Diagnostics);

        return choice;

        bool mayTake(Constructor candidate)
        {
            var closing = TypeSubstitution.ForReceiver(constructed);
            var parameters = candidate.ParametersList;
            var rest = Enumerable.Range(0, Math.Min(parameters.Count, arguments.Count))
                .Where(i => argumentIsRef[i] || !IsTakenByCSharp(arguments[i], closing.Apply(parameters[i].Type, context.ProgramModel.TypeInterner), ctx, context))
                .ToList();

            if(rest.Count == 0 || rest.Count == arguments.Count)
            {
                return rest.Count == 0;
            }

            var remaining = new Constructor(candidate.Name, candidate.ReturnType, rest.ConvertAll(i => parameters[i]), candidate.Modifiers)
            {
                DeclaringType = candidate.DeclaringType,
            };

            return ExpressionBinder.ChooseConstructor(
                [remaining], rest.ConvertAll(i => arguments[i]), rest.ConvertAll(i => argumentIsRef[i]), constructed, written: null, ctx, context,
                judgesLone: true).Choice.Selected is not null;
        }
    }

    private static bool IsTakenByCSharp(Expression argument, IMistType slot, BindingContext ctx, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;

        if(slot is IFunctionType function && argument is LambdaExpression or MethodGroupExpression)
        {
            var target = interner.GetOrCreateFunctionType(
                [.. function.ParameterTypes.Select(taken => EmittedType.IsRoot(taken) ? UnknownType.Instance : taken)], function.ReturnType);

            return argument is MethodGroupExpression group
                ? MethodGroupConversion.Accepts(group, target, interner, context.Resolver.ConstructTask)
                : argument is LambdaExpression { Node: LambdaExpressionNode written } lambda
                    && new LambdaTrials(ctx, context).Fits(new UnboundLambdaExpression(written), target)
                    && (!OptionalUnion.IsVoid(function.ReturnType) || IsStatement(lambda));
        }

        return SpannedElement(argument.Type) is { } element
                && slot is ConstructedType { Definition: var spanning, TypeArguments: [var spanned, ..] } && RunTimeClosings.IsSpan(spanning)
            ? element == spanned.FullyQualifiedName
            : StandardConversion.Exists(argument.Type, slot, interner);
    }

    private static bool IsStatement(LambdaExpression lambda)
    {
        var result = ((IFunctionType)lambda.Type).ReturnType;

        return OptionalUnion.IsVoid(lambda.IsAsync ? TaskResult.Of(result) ?? result : result)
            || lambda.Result is InvocationExpression or NewExpression or AssignmentExpression or CompoundAssignmentExpression;
    }

    private static string? SpannedElement(IMistType written)
    {
        var type = EmittedType.Stored(written, interner: null);

        if(type.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName)
        {
            return WellKnownTypes.Char.FullyQualifiedName;
        }

        var element = type is ConstructedType { Definition: var definition, TypeArguments: [var spanned, ..] } && RunTimeClosings.IsSpan(definition)
            ? spanned
            : Indexability.ArrayElement(type);

        return element?.FullyQualifiedName;
    }
}