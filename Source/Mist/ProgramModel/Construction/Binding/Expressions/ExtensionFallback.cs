using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The most specific extension blocks answer a call wherever one of their methods takes its arguments, and the less
/// specific ones join the choice only where none does (extension-methods Requirements 11.3 and 11.5). A lone method
/// is chosen without asking whether it takes the arguments, so the call it would make is judged as Stage 5 judges it.
/// A call nothing answers keeps the error the most specific blocks give it. The attempt that decides a call is kept
/// as its binding, so asking costs nothing where the most specific blocks answer, unless it declared or narrowed
/// something in the scope it was given, which the enclosing scope has to be told by binding the call there.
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

        var first = attempt(group);

        if(!first.Answers && attempt(group.Widened()) is { Answers: true } second)
        {
            return settle(second, group.Widened(), answered: false);
        }

        return settle(first, group, answered: true);

        Expression settle(Attempt attempted, MethodGroupExpression candidates, bool answered)
        {
            readings.Made(meeting, answered);

            if(attempted.Keep is not { } keep)
            {
                return bind(candidates);
            }

            keep();
            return attempted.Bound;
        }

        Attempt attempt(MethodGroupExpression candidates)
        {
            var enclosing = ctx.Scope;
            var scope = new BodyScope(enclosing);
            var (bound, keepIndexes, keepRecords) = (default(Expression)!, default(Action)!, default(Action)!);
            ctx.Scope = scope;

            try
            {
                var withheld = context.Diagnostics.Withhold(() => ((bound, keepIndexes), keepRecords) =
                    context.ProgramModel.Attempting(() => ctx.IndexReadings.Attempting(() => bind(candidates))));
                var answers = !withheld.Occurrences.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    && !PriorFailure.Of(bound)
                    && bound is not ErrorExpression
                    && CallsOf(bound, node).All(call => Takes(call, context.ProgramModel.TypeInterner));
                var leavesNothing = scope.HoldsNothing && !ctx.ArithmeticFacts.ContainsKey(scope) && !ctx.DecimalFacts.ContainsKey(scope);

                return new Attempt(bound, answers, leavesNothing ? withheld.Commit + keepIndexes + keepRecords : null);
            }
            finally
            {
                ctx.Scope = enclosing;
            }
        }
    }

    private sealed record Attempt(Expression Bound, bool Answers, Action? Keep);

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

            return targets.All(target => target.Value?.Type is not ErrorType
                && Assignability.Judge(target, interner) is null
                && (target.Value is not (LambdaExpression or ArrayLiteralExpression or SwitchExpression) || holds(target.Value)));
        }
    }
}