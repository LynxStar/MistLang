using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitResumedRef(LocalDeclarationStatement declaration, IEnumerable<Statement>? following,
        DiagnosticBag diagnostics)
    {
        var local = declaration.Local;
        var lender = StructLeases.ResumableLender(declaration.Initializer, LifetimeLowering.Active.Tiers);
        var reason = RefReplayRefusal(lender, local, following);
        if(reason is null)
        {
            LocalNames.BindLocationAlias(local, lender!);
            return;
        }

        if((local.DeclarationNode ?? declaration.Initializer?.Node) is { } at)
        {
            LocalNames.RefusedAlias(local);
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.LentLocationInAsync, at, null,
                new NameValue(local.Name), new EnumValue(reason));
        }
    }

    private static string? RefReplayRefusal(LocalVariable? lender, LocalVariable local, IEnumerable<Statement>? following)
    {
        if(lender is null)
        {
            return "its lender must be a directly named, unnarrowed, non-stack-only value local with its own storage, not a lease, ref alias, parameter or other indirect location";
        }

        if(!SameLocationType(local.Type, lender.Type))
        {
            return "the alias and lender require different storage types";
        }

        if(following is null)
        {
            return "its remaining scope cannot be replayed";
        }

        var statements = following.ToList();
        var refusal = ReplayRefusal(statements, local);
        if(refusal is not null)
        {
            return refusal;
        }

        return local.IsReadonly
            ? statements.SelectMany(BodyWalker.DescendantsAndSelf).Select(node => ReadonlyUseRefusal(node, local)).FirstOrDefault(reason => reason is not null)
            : null;
    }

    internal static string? ReadonlyUseRefusal(object node, LocalVariable local)
    {
        const string qualification = "it is used where replay cannot retain the readonly qualification of its storage";
        const string implicitReceiver = "replay of a readonly ref used as a value-type pattern or iteration receiver is not supported";
        const string locationArgument = "replay of a readonly ref passed by location is not supported";
        return node switch
        {
            IsPatternExpression test when ReadonlyValueReceiver(test.Scrutinee, local) => implicitReceiver,
            SwitchExpression selection when ReadonlyValueReceiver(selection.Scrutinee, local) => implicitReceiver,
            ForEachStatement loop when ReadonlyValueReceiver(loop.Collection, local) => implicitReceiver,
            MemberAccessExpression { Member: not FieldResult, Receiver: var receiver } when ReadonlyValueReceiver(receiver, local) => qualification,
            ExtensionPropertyAccessExpression property when ReadonlyValueReceiver(property.Receiver, local) => qualification,
            IndexExpression index when ReadonlyValueReceiver(index.Receiver, local) => qualification,
            CloneExpression clone when ReadonlyValueReceiver(clone.Source, local) => qualification,
            AssignmentExpression assignment when RefStorage(assignment.Target, local) => qualification,
            CompoundAssignmentExpression compound when RefStorage(compound.Target, local) => qualification,
            ReplaceExpression replace when RefStorage(replace.Slot, local) => qualification,
            SwapExpression swap when RefStorage(swap.Left, local) || RefStorage(swap.Right, local) => qualification,
            InvocationExpression call when RefArgumentsUse(call.Arguments, call.Signature, call.ParameterTypes, local) => locationArgument,
            NewExpression creation when RefArgumentsUse(creation.Arguments, creation.Constructor, creation.ParameterTypes, local) => locationArgument,
            LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false }, Initializer: { } initializer }
                when RefStorage(initializer, local) => qualification,
            ReturnStatement { IsRef: true, Value: { } value } when RefStorage(value, local) => qualification,
            _ => null,
        };
    }

    private static bool ReadonlyValueReceiver(Expression receiver, LocalVariable local)
    {
        return !TypeNameEmitter.IsReferenceKind(receiver.Type) && RefStorage(receiver, local);
    }

    private static bool RefStorage(Expression expression, LocalVariable local)
    {
        return expression switch
        {
            LocalReferenceExpression reference => ReferenceEquals(reference.Local, local),
            MemberAccessExpression { Receiver: var receiver } when !TypeNameEmitter.IsReferenceKind(receiver.Type)
                => RefStorage(receiver, local),
            IndexExpression index when !TypeNameEmitter.IsReferenceKind(index.Receiver.Type) => RefStorage(index.Receiver, local),
            TupleLiteralExpression tuple => tuple.Elements.Any(element => RefStorage(element, local)),
            _ => false,
        };
    }

    private static bool RefArgumentsUse(IReadOnlyList<Expression> arguments, Method? method,
        IReadOnlyList<IMistType>? targets, LocalVariable local)
    {
        if(method is null)
        {
            return false;
        }

        var declaration = AsyncPromotion.Declaration(method);
        var parameters = declaration.ParametersList;
        for(var index = 0; index < arguments.Count; index++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, index);
            var source = LocationOperand(arguments[index]);
            if(slot >= parameters.Count || !RefStorage(source, local))
            {
                continue;
            }

            var parameter = parameters[slot];
            var target = targets is not null && slot < targets.Count ? targets[slot] : null;
            if(ArgumentKeywords.BorrowsByRef(parameter, method)
                ? PlanArgument(arguments, index, target).KindFor(source, readOnly: false) != LocationKind.Temporary
                : LendingConvention.PassesLocation(parameter, AsyncPromotion.EmitsAsync(declaration) ? declaration : null))
            {
                return true;
            }
        }

        return false;
    }

    private static bool RefReadsResumed(IReadOnlyList<Statement> following, LocalVariable local)
    {
        if(!following.Any(statement => Reads(statement, local)))
        {
            return false;
        }

        var body = new Block(new BlockNode()) { Statements = following };
        var nodes = BodyWalker.DescendantsAndSelf(body, false,
                (node, nested) => nested || node is LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true })
            .Where(entry => !entry.State).Select(entry => entry.Node).ToList();
        var awaits = nodes.Select(node => EvaluatedAwait(node, awaitsCleanup))
            .OfType<Expression>()
            .ToHashSet<Expression>(ReferenceEqualityComparer.Instance);
        var deferred = DeferredAwaits(nodes);
        if(awaits.Count == 0 && deferred.Count == 0)
        {
            return false;
        }

        var graph = FlowGraphBuilder.Build(body);
        var flow = FlowSolution<RefAwaitState>.Solve(graph, new RefSuspension(awaits, deferred), RefAwaitState.Before);
        var resumed = false;
        flow.Replay((state, step) => resumed |= state.Awaited && UsesRef(step, local));
        return resumed;
    }

    internal static Expression? EvaluatedAwait(object node, bool awaitsConditionalTasks)
    {
        return node switch
        {
            Expression expression when CompletesPromoted(expression) || TaskResult.Dropped(expression) is not null => expression,
            ExpressionStatement { Expression: var call } when awaitsConditionalTasks && DropInsertion.CompletesConditionalTaskImmediately(call) => call,
            _ => null,
        };
    }

    private static Dictionary<object, object> DeferredAwaits(IEnumerable<object> nodes)
    {
        var scopes = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes)
        {
            if(node is Block block)
            {
                for(var index = 0; index < block.Statements.Count; index++)
                {
                    if(AwaitsAtExit(block.Statements, index, out _))
                    {
                        scopes[block.Statements[index]] = block;
                    }
                }
            }
            else if(node is ForStatement { Initializer: LocalDeclarationStatement declaration } loop
                && TaskResult.Awaits(declaration.Local.Type)
                && DropInsertion.ReleaseOf(declaration, LifetimeLowering.Active) is not LifetimeRelease.None)
            {
                scopes[declaration] = loop;
            }
        }

        return scopes;
    }

    private static bool UsesRef(FlowStep step, LocalVariable local)
    {
        if(step.Node is NewExpression creation)
        {
            return step.Kind == (creation.Initializer.Count > 0 ? FlowStepKind.Run : FlowStepKind.Evaluate)
                && RefArgumentsUse(creation.Arguments, creation.Constructor, creation.ParameterTypes, local);
        }

        if(step.Kind != FlowStepKind.Evaluate)
        {
            return false;
        }

        // A reference passed by location is consumed at the operation, after its other operands have run.
        return step.Node switch
        {
            LocalReferenceExpression reference => ReferenceEquals(reference.Local, local),
            AssignmentExpression assignment => RefStorage(assignment.Target, local),
            CompoundAssignmentExpression compound => RefStorage(compound.Target, local),
            ReplaceExpression replace => RefStorage(replace.Slot, local),
            SwapExpression swap => RefStorage(swap.Left, local) || RefStorage(swap.Right, local),
            InvocationExpression call => RefArgumentsUse(call.Arguments, call.Signature, call.ParameterTypes, local)
                || (call.Receiver is MemberAccessExpression access && !TypeNameEmitter.IsReferenceKind(access.Receiver.Type)
                    && RefStorage(access.Receiver, local)),
            IndexExpression index => !TypeNameEmitter.IsReferenceKind(index.Receiver.Type) && RefStorage(index.Receiver, local),
            LocalFunctionStatement or LambdaExpression or AsyncBlockExpression or AsyncExpression { IsLift: true } => Reads(step.Node, local),
            _ => false,
        };
    }

    private readonly record struct RefAwaitState(bool Awaited, ImmutableHashSet<object> Pending)
    {
        public static RefAwaitState Before { get; } = new(false, ImmutableHashSet.Create<object>(ReferenceEqualityComparer.Instance));

        public static RefAwaitState After { get; } = Before with { Awaited = true };
    }

    private sealed class RefSuspension(HashSet<Expression> awaits, Dictionary<object, object> deferred) : IFlowLattice<RefAwaitState>
    {
        public RefAwaitState Join(RefAwaitState left, RefAwaitState right)
        {
            return left.Awaited || right.Awaited ? RefAwaitState.After : new RefAwaitState(false, left.Pending.Union(right.Pending));
        }

        public bool Same(RefAwaitState left, RefAwaitState right)
        {
            return left.Awaited == right.Awaited && left.Pending.SetEquals(right.Pending);
        }

        public RefAwaitState Transfer(RefAwaitState state, FlowStep step)
        {
            if(state.Awaited || (step.Kind == FlowStepKind.Evaluate && step.Node is Expression expression && awaits.Contains(expression))
                || (step.Kind == FlowStepKind.Leave && state.Pending.Contains(step.Node)))
            {
                return RefAwaitState.After;
            }

            if(step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.End
                && deferred.TryGetValue(step.Node, out var scope))
            {
                return state with { Pending = state.Pending.Add(scope) };
            }

            return state;
        }
    }
}