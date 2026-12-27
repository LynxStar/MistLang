using Mist.Common.Diagnostics;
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
/// as its binding, so asking costs nothing where the most specific blocks answer. Each attempt therefore binds in the
/// call's own scope, where what its arguments declare or narrow has to stand afterwards, and one that is not kept is
/// undone there.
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
        var meeting = readings.At(node, group, ctx);

        if(readings.Known(meeting) is { } known)
        {
            return bind(known ? group : group.Widened());
        }

        var untouched = ctx.Scope.Remember();
        var (decided, wantsEnums) = ctx.Enums.Withhold(decide);

        if(wantsEnums && !decided.Kept.Answers && !ctx.Enums.IsWithheld)
        {
            untouched();
            decided = decide();
        }

        readings.Made(meeting, decided.Answered);
        decided.Kept.Keep();
        return decided.Kept.Bound;

        (Attempt Kept, bool Answered) decide()
        {
            var first = attempt(group);

            if(first.Answers)
            {
                return (first, true);
            }

            var asFirstLeft = ctx.Scope.Remember();
            untouched();

            if(attempt(group.Widened()) is { Answers: true } second)
            {
                return (second, false);
            }

            asFirstLeft();
            return (first, true);
        }

        Attempt attempt(MethodGroupExpression candidates)
        {
            var (bound, keepIndexes, keepRecords) = (default(Expression)!, default(Action)!, default(Action)!);
            var withheld = context.Diagnostics.Withhold(() => ((bound, keepIndexes), keepRecords) =
                context.ProgramModel.Attempting(() => ctx.IndexReadings.Attempting(() => bind(candidates))));
            var answers = !withheld.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                && !PriorFailure.Of(bound)
                && bound is not ErrorExpression
                && CallsOf(bound, node).All(call => Takes(call, context.ProgramModel.TypeInterner));

            return new Attempt(bound, answers, withheld.Commit + keepIndexes + keepRecords);
        }
    }

    private sealed record Attempt(Expression Bound, bool Answers, Action Keep);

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