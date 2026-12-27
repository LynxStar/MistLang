using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class EscapeAnalyzer
{
    private static void JudgeFrames(AnalysisContext context, SourceRoot root)
    {
        var nodes = BodyWalker.DescendantsAndSelf(root.Root).ToList();
        var scopes = RefLocalScopes.Of(root.Root, context.Graphs.Compounds);
        foreach(var rebind in nodes.OfType<RefRebindStatement>())
        {
            if(scopes.OutlivesSource(rebind) && !context.HasFailure(rebind.Source))
            {
                context.Report(ProgramAnalysisDiagnostics.RefRebindEscapes, rebind.Source.Node, [rebind.Source], new NameValue(rebind.Local!.Name));
            }
        }

        if(!nodes.Any(node => node is ReturnStatement { IsRef: true } || (node is Expression expression && RefStructs.Is(expression.Type))))
        {
            return;
        }

        var lattice = new FrameLifetimes(FrameLifetimes.ScrutineesIn(nodes), scopes);
        var returned = root.Root is Expression body && IsGetterBody(root.Member, body) ? body : null;
        JudgeFrames(context, lattice, context.GraphOf(root), root.Root, FrameLifetimes.Nothing, returned);
    }

    private static void JudgeFrames(
        AnalysisContext context, FrameLifetimes lattice, FlowGraph graph, object body, ImmutableDictionary<LocalVariable, LocalFrame> entry, Expression? returned)
    {
        var stores = new Lazy<RefLocalScopes>(() => RefLocalScopes.OfStores(body, context.Graphs.Compounds));
        var solution = FlowSolution<ImmutableDictionary<LocalVariable, LocalFrame>>.Solve(graph, lattice, entry);
        solution.Replay((state, step) => JudgeFrameStep(context, lattice, graph, stores, state, step));

        if(returned is not null && solution.ReachesExit)
        {
            JudgeReturned(context, returned, solution.AtExit);
        }
    }

    private static void JudgeFrameStep(
        AnalysisContext context, FrameLifetimes lattice, FlowGraph graph, Lazy<RefLocalScopes> stores, ImmutableDictionary<LocalVariable, LocalFrame> state, FlowStep step)
    {
        if(step.Kind != FlowStepKind.Evaluate)
        {
            return;
        }

        switch(step.Node)
        {
            case ReturnStatement { IsRef: true, Value: { } value }
                when StorageLocations.NotALocation(value) is null
                    && FrameScopes.Referent(value, state) is { } origin:
                context.Report(ProgramAnalysisDiagnostics.RefReturnEscapes, value.Node, [value], new NameValue(Describe(value)), new NameValue(origin));
                break;

            case ReturnStatement { IsRef: false, Value: { } value }:
                JudgeReturned(context, value, state);
                break;

            case AssignmentExpression { IsCoalescing: false } assignment:
                JudgeStored(context, assignment.Target, assignment.Value, stores, state);
                break;

            case CompoundAssignmentExpression compound:
                JudgeFrameStep(context, lattice, graph, stores, state, step with { Node = context.Graphs.Compounds.LongForm(compound) });
                break;

            case SwapExpression or ReplaceExpression:
                foreach(var (target, value) in Exchanges.Stores(step.Node))
                {
                    JudgeStored(context, target, value, stores, state);
                }

                break;

            case InvocationExpression call:
                JudgeLent(context, call.Signature, Operands.ReceiverOf(call), call.Arguments, call.Parameters, state);
                break;

            case NewExpression creation:
                JudgeLent(context, creation.Constructor, null, creation.Arguments, creation.Constructor?.ParametersList, state);
                break;

            case LambdaExpression lambda when graph.Nested.TryGetValue(lambda, out var nested):
                JudgeFrames(context, lattice, nested, lambda, state, lambda.Result);
                break;

            case LocalFunctionStatement or AsyncBlockExpression when graph.Nested.TryGetValue(step.Node, out var nested):
                JudgeFrames(context, lattice, nested, step.Node, state, returned: null);
                break;
        }
    }

    private static void JudgeStored(
        AnalysisContext context, Expression target, Expression value, Lazy<RefLocalScopes> stores, ImmutableDictionary<LocalVariable, LocalFrame> state)
    {
        if(!RefStructs.Is(target.Type) || FrameScopes.Value(value, state) is not { } origin)
        {
            return;
        }

        var destination = FrameScopes.Destination(target, state);
        if(destination is null && FrameScopes.Destination(target, FrameLifetimes.Nothing) is { } wider && stores.Value.OutlivesValue(target, value))
        {
            destination = (wider.Where, "its declaration gave it a wider scope, so it may be used after that storage ends");
        }

        if(destination is var (where, why))
        {
            context.Report(
                ProgramAnalysisDiagnostics.StackSpanStored, value.Node, [value],
                DiagnosticSnapshot.Type(value.Type), new NameValue(origin), new NameValue(where), new NameValue(why));
        }
    }

    private static void JudgeReturned(AnalysisContext context, Expression value, ImmutableDictionary<LocalVariable, LocalFrame> state)
    {
        if(RefStructs.Is(value.Type) && FrameScopes.Value(value, state) is { } origin)
        {
            context.Report(ProgramAnalysisDiagnostics.StackSpanReturned, value.Node, [value], DiagnosticSnapshot.Type(value.Type), new NameValue(origin));
        }
    }

    private static void JudgeLent(
        AnalysisContext context, Method? callee, Expression? receiver, IReadOnlyList<Expression> arguments,
        IReadOnlyList<Parameter>? parameters, ImmutableDictionary<LocalVariable, LocalFrame> state)
    {
        var destinations = new List<(Expression Site, string Where, string Why)>();

        if(receiver is not null && callee is { Modifiers.IsStatic: false } && RefStructs.Is(receiver.Type)
            && FrameScopes.Destination(receiver, state) is { } held && WritesReceiver(context, callee))
        {
            destinations.Add((receiver, held.Where, held.Why));
        }

        for(var i = 0; i < arguments.Count && parameters is not null && i < parameters.Count; i++)
        {
            if(parameters[i].Modifier is { IsRef: true, IsReadonly: false } && RefStructs.Is(arguments[i].Type)
                && FrameScopes.Destination(arguments[i], state) is { } written)
            {
                destinations.Add((arguments[i], written.Where, written.Why));
            }
        }

        if(destinations is not [var destination, ..])
        {
            return;
        }

        foreach(var argument in arguments.Where(argument => !destinations.Exists(each => ReferenceEquals(each.Site, argument))))
        {
            if(RefStructs.Is(argument.Type) && FrameScopes.Value(argument, state) is { } origin)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.StackSpanPassed, argument.Node, [argument],
                    DiagnosticSnapshot.Type(argument.Type), new NameValue(origin), new NameValue(callee!.Name), new NameValue(destination.Where), new NameValue(destination.Why));
            }
        }
    }

    private static bool WritesReceiver(AnalysisContext context, Method callee)
    {
        if(callee is { DeclaringBlock: not null, Modifiers.IsClrProjected: false })
        {
            return ExtensionReceivers.BorrowedLocation(callee, context.Model.Clones,
                method => OwnershipResults.Of(context).Signatures.Of(method).Level) is not null;
        }

        return !callee.Modifiers.IsReadonly && callee.DeclaringType is not StructType { Modifiers.IsReadonly: true };
    }

    private static bool IsGetterBody(object? member, Expression body)
    {
        return member switch
        {
            Property property => ReferenceEquals(property.Getter?.ExpressionBody, body),
            Indexer indexer => ReferenceEquals(indexer.Getter?.ExpressionBody, body),
            _ => false,
        };
    }

    internal static string Describe(Expression value)
    {
        return value switch
        {
            LocalReferenceExpression local => $"'{local.Local.Name}'",
            FieldReferenceExpression field => $"field '{field.Field.Name}'",
            MemberAccessExpression { Member: FieldResult found } => $"field '{found.Field.Name}'",
            IndexExpression { Receiver: LocalReferenceExpression receiver } => $"an element of '{receiver.Local.Name}'",
            IndexExpression => "an element",
            InvocationExpression { Signature: { } method } => $"the result of '{method.Name}'",
            ThisExpression => "'this'",
            ImplicitConversionExpression conversion => Describe(conversion.Operand),
            _ => "this reference",
        };
    }
}