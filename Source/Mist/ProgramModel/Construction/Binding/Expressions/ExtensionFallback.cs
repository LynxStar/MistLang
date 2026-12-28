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
/// as its binding, so asking costs nothing where the most specific blocks answer. Only its declarations and narrowings belong to the call's scope.
/// </summary>
internal static class ExtensionFallback
{
    internal static Expression Bind(
        SyntaxNode node, MethodGroupExpression group, ArgumentListNode? arguments, BindingContext ctx, BuilderContext context,
        Func<MethodGroupExpression, BindingContext, BuilderContext, Expression> bind)
    {
        var written = arguments?.GetAllExpressions() ?? [];

        if(!group.LessSpecific.Any(method => ValuePack.AcceptsCount(method.ParametersList, written.Length))
            && !(group.LessSpecific.Count > 0 && written.Any(HoldsSpread)))
        {
            return bind(group, ctx, context);
        }

        var readings = ctx.ExtensionReadings;
        var meeting = readings.At(node, group, ctx);

        if(readings.Known(meeting) is { } known)
        {
            return bind(known ? group : group.Widened(), ctx, context);
        }

        var (decided, wantsEnums) = ctx.Enums.Withhold(decide);

        if(wantsEnums && !decided.Answers && !ctx.Enums.IsWithheld)
        {
            decided = decide();
        }

        readings.Made(meeting, decided.Specific);
        return decided.Kept.Apply();

        (BindingAttempt<Expression> Kept, bool Specific, bool Answers) decide()
        {
            var first = ctx.Attempt(context, (child, builder) => bind(group, child, builder));
            if(answers(first))
            {
                return (first, true, true);
            }

            var second = ctx.Attempt(context, (child, builder) => bind(group.Widened(), child, builder));
            return answers(second) ? (second, false, true) : (first, true, false);
        }

        bool answers(BindingAttempt<Expression> attempt)
        {
            return !attempt.Failed && !PriorFailure.Of(attempt.Bound)
                && attempt.Bound is not ErrorExpression
                && CallsOf(attempt.Bound, node).All(call => Takes(call, context.ProgramModel.TypeInterner));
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

    private static bool Takes(InvocationExpression call, TypeInterner interner)
    {
        return !RefArguments.Unwritten(call).Any()
            && !StrayRefAnalyzer.Of(call.Arguments, call.Parameters, call.WrittenRef).Any()
            && (call.Method?.ReceiverBlock is not { } block || ExtensionRanking.Admits(block, call.Method.BlockClosing, interner, CloneDerivation.Empty))
            && holds(call);

        bool holds(object part)
        {
            var targets = part is LambdaExpression { Body: { } body }
                ? LambdaBinder.Returns(body).SelectMany(returned => ValueTargets.Of(returned, interner))
                : ValueTargets.Of(part, interner);

            return targets.All(target => target.Value?.Type is not ErrorType
                && Assignability.Judge(target, interner) is null
                && (target.Value is not (LambdaExpression or ArrayLiteralExpression or SwitchExpression) || holds(target.Value)));
        }
    }
}