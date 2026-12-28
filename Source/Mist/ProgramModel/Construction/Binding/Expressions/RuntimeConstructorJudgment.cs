using Mist.Backends.CSharpTranspiler.AmbientProvider.Conversions;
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

        var interner = context.ProgramModel.TypeInterner;
        var emitted = EmittedArgument.Describe(arguments, interner);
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
                .Where(i => argumentIsRef[i] || !emitted[i].StandardTo(
                    closing.Apply(parameters[i].Type, interner), target => accepts(arguments[i], target)).CanPass)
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

        bool accepts(Expression argument, IFunctionType target)
        {
            return argument is MethodGroupExpression group
                ? MethodGroupConversion.Accepts(group, target, interner, context.Resolver.ConstructTask)
                : argument is LambdaExpression { Node: LambdaExpressionNode written }
                    && new LambdaTrials(ctx, context).Fits(new UnboundLambdaExpression(written), target);
        }
    }
}