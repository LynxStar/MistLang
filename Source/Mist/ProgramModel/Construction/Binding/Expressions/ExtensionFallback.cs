using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The most specific extension blocks answer a call wherever one of their methods takes its arguments, and the less
/// specific ones join the choice only where none does (extension-methods Requirements 11.3 and 11.5). A lone method
/// is chosen without asking whether it takes the arguments, so the call it would make is judged as Stage 5 judges it.
/// A call nothing answers keeps the error the most specific blocks give it.
/// </summary>
internal static class ExtensionFallback
{
    internal static Expression Bind(
        SyntaxNode node, MethodGroupExpression group, ArgumentListNode? arguments, BindingContext ctx, BuilderContext context,
        Func<MethodGroupExpression, Expression> bind)
    {
        var written = arguments?.GetAllExpressions() ?? [];

        if(!group.LessSpecific.Any(method => ValuePack.AcceptsCount(method.ParametersList, written.Length))
            && !(group.LessSpecific.Count > 0 && written.Any(HoldsSpread)))
        {
            return bind(group);
        }

        var readings = ctx.ExtensionReadings;

        if(readings.Known(node) is { } known)
        {
            readings.Made(node, known);
            return bind(known ? group : group.Widened());
        }

        var (answered, tried) = readings.Trying(() => answers(group));

        if(!answered && readings.Trying(() => answers(group.Widened())) is (true, var widened))
        {
            readings.Made(node, false);
            return readings.AsTried(widened, () => bind(group.Widened()));
        }

        readings.Made(node, true);
        return readings.AsTried(tried, () => bind(group));

        bool answers(MethodGroupExpression candidates)
        {
            var (bound, failed) = ctx.IndexReadings.Trying(() => FlagsBinder.Trial(() => bind(candidates), ctx, context), followed: false);
            return !failed && !PriorFailure.Of(bound) && bound is not ErrorExpression && CallsOf(bound, node).All(call => Takes(call, context.ProgramModel.TypeInterner));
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
            && (call.Method?.ReceiverBlock is not { } block || ExtensionRanking.Admits(block, call.Method.BlockClosing, interner))
            && holds(call);

        bool holds(object part)
        {
            var targets = part is LambdaExpression { Body: { } body }
                ? LambdaBinder.Returns(body).SelectMany(returned => ValueTargets.Of(returned, interner))
                : ValueTargets.Of(part, interner);

            return targets.All(target => Assignability.Judge(target, interner) is null
                && (target.Value is not (LambdaExpression or ArrayLiteralExpression or SwitchExpression) || holds(target.Value)));
        }
    }
}