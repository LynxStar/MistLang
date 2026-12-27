using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The tuples a pure function reads from around it that something can write after it captured them (purity Requirement
/// 16.4). <see cref="OriginSurvey.Assigned"/> refuses every captured local that is assigned anywhere. A tuple's elements
/// are asked in flow order instead, because a program that finishes writing them before the capture is valid. A path
/// through the tuple's own declaration reaches a new variable, which the function did not capture.
/// </summary>
internal static class CapturedTupleWrites
{
    public static IEnumerable<LocalReferenceExpression> Of(FlowGraphs flowGraphs, object function, IReadOnlyList<object> innermostFirst)
    {
        if(!BodyWalker.DescendantsAndSelf(function).Any(node => HoldsTuple(node) || Runs.Entered(node) is not null))
        {
            yield break;
        }

        var functions = innermostFirst.Append(function).SelectMany(BodyWalker.DescendantsAndSelf).OfType<LocalFunctionStatement>()
            .DistinctBy<LocalFunctionStatement, object>(declared => declared.Function, ReferenceEqualityComparer.Instance)
            .ToDictionary<LocalFunctionStatement, object>(declared => declared.Function, ReferenceEqualityComparer.Instance);
        var runs = new Runs(functions);
        var answers = new Dictionary<LocalVariable, bool>(ReferenceEqualityComparer.Instance);

        foreach(var read in runs.Of(function).Where(HoldsTuple).Cast<LocalReferenceExpression>())
        {
            if(!answers.TryGetValue(read.Local, out var written))
            {
                answers[read.Local] = written = OwnerOf(read.Local, function, innermostFirst) is { } owner && IsWrittenAfter(flowGraphs, read.Local, function, owner, runs);
            }

            if(written)
            {
                yield return read;
            }
        }
    }

    private static bool HoldsTuple(object node)
    {
        return node is LocalReferenceExpression read && OwnedTypes.Unwrapped(read.Local.Type) is ITupleType;
    }

    private static object? OwnerOf(LocalVariable local, object function, IReadOnlyList<object> scopes)
    {
        return Declares(function, local) ? null : scopes.FirstOrDefault(scope => Declares(scope, local)) ?? (scopes.Count == 0 ? null : scopes[^1]);
    }

    private static bool Declares(object scope, LocalVariable local)
    {
        return scope switch
        {
            LambdaExpression lambda => Captures.OwnNames(lambda.Parameters, Captures.Inside(lambda)).Contains(local),
            LocalFunctionStatement function => Captures.OwnNames(function.Parameters, Captures.Inside(function)).Contains(local),
            FunctionReferenceExpression => false,
            _ => Captures.OwnNames([], [.. BodyWalker.DescendantsAndSelf(scope)]).Contains(local),
        };
    }

    private static bool IsWrittenAfter(FlowGraphs flowGraphs, LocalVariable local, object function, object owner, Runs runs)
    {
        if(BodyOf(owner) is not { } body || !flowGraphs.SurveyOf(body, isClosure: false).ElementsWritten.Contains(local))
        {
            return false;
        }

        var writes = ValueWrites.To(flowGraphs, body, local).ToHashSet(ReferenceEqualityComparer.Instance);
        if(writes.Count == 0)
        {
            return false;
        }

        var ordered = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return follows(body);

        bool follows(object run)
        {
            if(!ordered.Add(run))
            {
                return false;
            }

            var steps = flowGraphs.GraphOf(run).Blocks
                .SelectMany(block => block.Steps.Select((step, at) => (Block: block, At: at, step.Node, step.Kind)))
                .Where(step => step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run && step.Node is not LocalFunctionStatement).ToList();
            var captures = steps.Where(step => isCapture(step.Node) || runs.Of(step.Node).Any(isCapture)).ToList();
            var writing = steps.Where(step => writes.Contains(step.Node) || runs.Of(step.Node).Any(writes.Contains)).ToList();

            return captures.Exists(capture => writing.Exists(write => (ReferenceEquals(write.Node, capture.Node) && followsInside(write.Node))
                || Reaches(capture.Block, capture.At, write.Node, local)
                || (Runs.IsKept(write.Node) && Reaches(write.Block, write.At, capture.Node, local))));
        }

        bool followsInside(object node)
        {
            return writes.Contains(node) || isCapture(node) || runs.RunOnceBy(node) is not { } entered || follows(entered);
        }

        bool isCapture(object node)
        {
            return function is LocalFunctionStatement declared ? ReferenceEquals(Runs.Entered(node), declared.Function) : ReferenceEquals(node, function);
        }
    }

    private static bool Reaches(FlowBlock from, int after, object target, LocalVariable local)
    {
        var seen = new HashSet<FlowBlock>();
        var pending = new Stack<(FlowBlock Block, int From)>([(from, after + 1)]);
        while(pending.TryPop(out var next))
        {
            var renewed = false;
            foreach(var step in next.Block.Steps.Skip(next.From))
            {
                if(ReferenceEquals(step.Node, target) && step.Kind is FlowStepKind.Evaluate or FlowStepKind.Run)
                {
                    return true;
                }

                if(step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind && ReferenceEquals(step.Variable, local))
                {
                    renewed = true;
                    break;
                }
            }

            foreach(var successor in renewed ? [] : next.Block.Successors.Where(seen.Add))
            {
                pending.Push((successor, 0));
            }
        }

        return false;
    }

    private static object? BodyOf(object scope)
    {
        return scope switch
        {
            LambdaExpression lambda => (object?)lambda.Body ?? lambda.Result,
            LocalFunctionStatement function => function.Body,
            _ => scope,
        };
    }

    private sealed class Runs(IReadOnlyDictionary<object, LocalFunctionStatement> functions)
    {
        private readonly Dictionary<object, IReadOnlyList<object>> known = new(ReferenceEqualityComparer.Instance);

        public IReadOnlyList<object> Of(object node)
        {
            if(BodyRunBy(node) is not { } start)
            {
                return [];
            }

            if(known.TryGetValue(start, out var found))
            {
                return found;
            }

            var nodes = new List<object>();
            var entered = new HashSet<object>(ReferenceEqualityComparer.Instance) { start };
            var pending = new Stack<object>([start]);
            while(pending.TryPop(out var body))
            {
                foreach(var inner in BodyWalker.DescendantsAndSelf(body))
                {
                    nodes.Add(inner);
                    if(Entered(inner) is { } called && functions.TryGetValue(called, out var function) && entered.Add(function.Body))
                    {
                        pending.Push(function.Body);
                    }
                }
            }

            return known[start] = nodes;
        }

        public static Method? Entered(object node)
        {
            return LocalFunctionReads.Entered(node) is { } method ? method.SourceDeclaration ?? method : null;
        }

        public static bool IsKept(object node)
        {
            return node is LambdaExpression or AsyncBlockExpression or FunctionReferenceExpression || Entered(node) is { Modifiers.IsAsync: true };
        }

        public object? RunOnceBy(object node)
        {
            return node is InvocationExpression or AsyncBlockExpression ? BodyRunBy(node) : null;
        }

        private object? BodyRunBy(object node)
        {
            return node switch
            {
                LambdaExpression or LocalFunctionStatement => BodyOf(node),
                AsyncBlockExpression block => block.Body,
                _ => Entered(node) is { } called ? functions.GetValueOrDefault(called)?.Body : null,
            };
        }
    }
}