using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The most specific extension blocks answer a call wherever one of their methods takes its arguments, and the less
/// specific ones join the choice only where none does (extension-methods Requirements 11.3 and 11.5). A lone method
/// is chosen without asking whether it takes the arguments, so the call it would make is judged as Stage 5 judges it.
/// A call nothing answers keeps the error the most specific blocks give it. The attempt that decides a call is kept
/// as its binding, so asking costs nothing where the most specific blocks answer.
/// </summary>
internal static class ExtensionFallback
{
    internal static Expression Bind(
        SyntaxNode node, MethodGroupExpression group, ArgumentListNode? arguments, BindingContext ctx, BuilderContext context,
        Func<MethodGroupExpression, BindingContext, BuilderContext, Expression> bind)
    {
        return (Expression)ExtensionCalls.Bind(new CallSite(node, group, arguments, ctx, context, bind));
    }

    private sealed class CallSite(
        SyntaxNode node, MethodGroupExpression group, ArgumentListNode? arguments, BindingContext ctx, BuilderContext context,
        Func<MethodGroupExpression, BindingContext, BuilderContext, Expression> bind) : IExtensionCallSite
    {
        private readonly ImmutableArray<ExpressionNode> written = arguments?.GetAllExpressions() ?? [];
        private ExtensionReadings.Meeting meeting;

        public int WiderCount => group.LessSpecific.Count;
        public int ArgumentCount => written.Length;
        public bool WantsEnums { get; private set; }
        public bool EnumsWithheld => ctx.Enums.IsWithheld;

        public bool AcceptsCount(int candidate)
        {
            return ValuePack.AcceptsCount(group.LessSpecific[candidate].ParametersList, written.Length);
        }

        public bool HoldsSpread(int argument)
        {
            return ExtensionFallback.HoldsSpread(written[argument]);
        }

        public bool? Known()
        {
            meeting = ctx.ExtensionReadings.At(node, group, ctx);
            return ctx.ExtensionReadings.Known(meeting);
        }

        public object Bind(bool specific)
        {
            return bind(specific ? group : group.Widened(), ctx, context);
        }

        public IExtensionTrial Attempt(bool specific)
        {
            return new Trial(ctx.Attempt(context, (child, builder) => bind(specific ? group : group.Widened(), child, builder)), node, context.ProgramModel.TypeInterner);
        }

        public ExtensionDecision Withhold(Func<ExtensionDecision> decide)
        {
            var (decision, wanted) = ctx.Enums.Withhold(decide);
            WantsEnums = wanted;
            return decision;
        }

        public void Made(bool specific)
        {
            ctx.ExtensionReadings.Made(meeting, specific);
        }
    }

    private sealed class Trial(BindingAttempt<Expression> attempt, SyntaxNode node, TypeInterner interner) : IExtensionTrial
    {
        public bool Failed => attempt.Failed;
        public bool PriorFailed => PriorFailure.Of(attempt.Bound);
        public bool IsError => attempt.Bound is ErrorExpression;

        public IEnumerable<object> Calls()
        {
            return CallsOf(attempt.Bound, node);
        }

        public bool MissingRef(object call)
        {
            return RefArguments.Unwritten(call).Any();
        }

        public bool StrayRef(object call)
        {
            var invocation = (InvocationExpression)call;
            return StrayRefAnalyzer.Of(invocation.Arguments, invocation.Parameters, invocation.WrittenRef).Any();
        }

        public bool ReceiverAdmitted(object call)
        {
            var invocation = (InvocationExpression)call;
            return invocation.Method?.ReceiverBlock is not { } block || ExtensionRanking.Admits(block, invocation.Method.BlockClosing, interner, CloneDerivation.Empty);
        }

        public IEnumerable<object> Targets(object part)
        {
            return part is LambdaExpression { Body: { } body }
                ? LambdaBinder.Returns(body).SelectMany(returned => ValueTargets.Of(returned, interner))
                : ValueTargets.Of(part, interner);
        }

        public bool HasError(object target)
        {
            return ((ValueTarget)target).Value?.Type is ErrorType;
        }

        public bool Assignable(object target)
        {
            return Assignability.Judge((ValueTarget)target, interner) is null;
        }

        public bool HasNested(object target)
        {
            return ((ValueTarget)target).Value is LambdaExpression or ArrayLiteralExpression or SwitchExpression;
        }

        public object NestedValue(object target)
        {
            return ((ValueTarget)target).Value ?? throw new InvalidOperationException();
        }

        public object Apply()
        {
            return attempt.Apply();
        }
    }

    private static bool HoldsSpread(ExpressionNode argument)
    {
        return argument.AsAssignmentOrNull() is { Group0: null } bare
            && AssignmentTargets.BarePostfix(bare.Target) is { Suffix: [.., SpreadSuffixPostfixSuffixNode] };
    }

    private static IEnumerable<InvocationExpression> CallsOf(Expression bound, SyntaxNode node)
    {
        for(var current = bound; current is InvocationExpression call && ReferenceEquals(call.Node, node); current = (call.Receiver as MemberAccessExpression)?.Receiver)
        {
            yield return call;
        }
    }

}