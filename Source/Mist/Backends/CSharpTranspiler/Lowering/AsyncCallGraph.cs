using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class AsyncCallGraph
{
    private readonly Dictionary<object, HashSet<object>> callers = [];
    // The drop effect here is evaluated before backend async promotion settles.
    private readonly Dictionary<Method, bool> receiverWritesOnDrop = [];

    public HashSet<object> Promoted { get; } = [];
    public HashSet<object> ThroughSpecial { get; } = [];

    public HashSet<object> AccessorContracts { get; } = [];

    public DropHierarchies Drops { get; }

    public AsyncCallGraph(Model model)
    {
        foreach(var dropping in model.TaskDrops.Dropping.Concat(model.TaskDrops.Dropping.Select(ViewedBodies.CopyOf).OfType<Method>()))
        {
            if(AsyncPromotion.CanPromote(dropping) && !IsSpecial(dropping))
            {
                _ = Promoted.Add(AsyncPromotion.Declaration(dropping));
            }
        }

        var bodies = EmittedSources.Bodies(model).ToList();
        foreach(var source in bodies.Where(source => source.Member is Method))
        {
            var method = (Method)source.Member!;
            if(AsyncPromotion.CanPromote(method) && !IsSpecial(method) && source.Root is Block body && ReleasesTask(body))
            {
                _ = Promoted.Add(method);
            }
        }

        foreach(var caller in model.TaskDrops.Callers.Where(caller => !IsSpecial(caller)))
        {
            foreach(var callee in model.TaskDrops.CalleesOf(caller))
            {
                if(!IsSpecial(callee))
                {
                    Register(callee, caller);
                }
            }
        }

        Close(Promoted);
        callers.Clear();

        foreach(var source in bodies)
        {
            object? caller = source.Member switch
            {
                Method method => method,
                Property property => AsyncAccessors.Owning(source.Root, property.Getter, property.Setter),
                Indexer indexer => AsyncAccessors.Owning(source.Root, indexer.Getter, indexer.Setter),
                _ => null,
            };
            if(caller is not null)
            {
                Scan(source.Root, caller);
            }

            foreach(var function in BodyWalker.DescendantsAndSelf(source.Root).OfType<LocalFunctionStatement>())
            {
                Scan(function.Body, function.Function);
            }

            foreach(var block in BodyWalker.DescendantsAndSelf(source.Root).OfType<AsyncBlockExpression>())
            {
                Scan(block.Body, block);
            }
        }

        Drops = new DropHierarchies(model);
        foreach(var (drop, other) in Drops.Linked())
        {
            Register(drop, other);
        }

        Close(Promoted);
        Drops.Settle(Promoted);
        ThroughSpecial.UnionWith(Promoted.Where(IsSpecial));
        Close(ThroughSpecial);
        if(Promoted.Any(member => member is PropertyAccessor))
        {
            foreach(var type in EmittedSources.Types(model).OfType<ConcreteType>())
            {
                AccessorContracts.UnionWith(ContextCalls.PropertyAnswers(type, model.TypeInterner).Select(answer => answer.Member.Member));
            }
        }
    }

    private static bool IsSpecial(object member)
    {
        return member is Constructor or PropertyAccessor or Operator or CastOperator;
    }

    private void Register(object? called, object caller)
    {
        if(called is null || !AsyncPromotion.CanPromote(caller))
        {
            return;
        }

        var key = called is Method method ? AsyncPromotion.Declaration(method) : called;
        if(!callers.TryGetValue(key, out var incoming))
        {
            callers.Add(key, incoming = []);
        }

        _ = incoming.Add(caller is Method owner ? AsyncPromotion.Declaration(owner) : caller);
    }

    // Only an async block suspends for a holder the lifetime plan follows. A member completes the task where it stands, because
    // a caller that cannot await, such as a synchronous delegate or a static initializer, may reach it.
    private static bool ReleasesTask(Block body, bool suspendsForHolders = false)
    {
        var lifetimes = LocalLifetimes.Plan(body);
        return DropInsertion.ReleasedBindings(body, lifetimes).Any(binding => DropInsertion.IsAwaitable(binding.Local.Type)
                && (suspendsForHolders || lifetimes.TaskOf(binding.Local) is null))
            || OwnNodes(body).Any(node => node is ExpressionStatement { Expression: not InvocationExpression { InAsyncContext: false } and var discarded }
                && DropInsertion.IsDiscardedTask(discarded))
            || (suspendsForHolders && ReleasesTarget(body, lifetimes));
    }

    private static bool ReleasesTarget(Block body, LifetimePlan lifetimes)
    {
        return OwnNodes(body).OfType<TupleDeconstructionStatement>().SelectMany(statement => statement.Targets)
            .Any(target => TaskResult.Awaits(target.Type) && lifetimes.ReleaseOf(target) is not LifetimeRelease.None);
    }

    private bool DropWritesReceiver(Method drop)
    {
        if(!receiverWritesOnDrop.TryGetValue(drop, out var writes))
        {
            writes = drop.DeclaringType is StructType receiver && AsyncReceiverWrites.Of(receiver, drop.Modifiers, drop.Body, followsRebinds: false);
            receiverWritesOnDrop.Add(drop, writes);
        }

        return writes;
    }

    private void Scan(object root, object caller)
    {
        if(caller is Constructor constructor)
        {
            Register(AsyncConstruction.Chained(constructor), caller);
        }

        if(root is Block body && AsyncPromotion.CanPromote(caller) && (IsSpecial(caller) || caller is Method { DeclaringType: null } or AsyncBlockExpression) && ReleasesTask(body, caller is AsyncBlockExpression))
        {
            _ = Promoted.Add(caller);
        }

        if(root is Block scope && AsyncPromotion.CanPromote(caller))
        {
            foreach(var binding in DropInsertion.ReleasedBindings(scope))
            {
                if(DropInsertion.StructDrop(binding.Local.Type) is { } drop && DropWritesReceiver(drop))
                {
                    Register(drop, caller);
                    if(drop.Modifiers.IsAsync)
                    {
                        _ = Promoted.Add(caller);
                    }
                }
            }
        }

        LifetimePlan? lifetimes = null;
        foreach(var node in OwnNodes(root))
        {
            switch(node)
            {
                case SwitchArm arm when promotesForPattern(arm, arm.Pattern):
                case IsPatternExpression test when promotesForPattern(test, test.Pattern):
                case ExpressionStatement statement when AsyncPromotion.CanPromote(caller)
                    && DropInsertion.CompletesConditionalTaskImmediately(statement.Expression):
                    _ = Promoted.Add(caller is Method method ? AsyncPromotion.Declaration(method) : caller);
                    break;
                case NewExpression creation:
                    Register(creation.Constructor, caller);
                    break;
                case InvocationExpression call:
                    Register(call.Method, caller);
                    if((IsSpecial(caller) || caller is AsyncBlockExpression) && TaskResult.Dropped(call) is not null)
                    {
                        _ = Promoted.Add(caller);
                    }

                    break;
                case Expression expression:
                    Register(AsyncAccessors.Called(expression), caller);
                    Register(AsyncOperators.Called(expression), caller);
                    if(expression is IndexExpression { Slice.Method: { } slice })
                    {
                        Register(slice, caller);
                    }

                    break;
            }
        }

        bool promotesForPattern(object test, Pattern pattern)
        {
            return AsyncPromotion.CanPromote(caller)
                && BodyWalker.DescendantsAndSelf(pattern).Any(node => node is Pattern { Binding: { } binding } && TaskResult.Awaits(binding.Type))
                && (lifetimes ??= LocalLifetimes.Plan(root, member: caller)).AwaitsPatternExit(test);
        }
    }

    private void Close(HashSet<object> reached)
    {
        var pending = new Queue<object>(reached);
        while(pending.TryDequeue(out var callee))
        {
            if(callers.TryGetValue(callee, out var incoming))
            {
                foreach(var caller in incoming.Where(reached.Add))
                {
                    pending.Enqueue(caller);
                }
            }
        }
    }

    internal static bool IsClosure(object node)
    {
        return node is LambdaExpression or AsyncExpression { IsLift: true } or AsyncBlockExpression;
    }

    internal static IEnumerable<object> OwnNodes(object root)
    {
        var pending = new Stack<object>();
        pending.Push(root);
        while(pending.TryPop(out var node))
        {
            yield return node;
            if(IsClosure(node) || node is LocalFunctionStatement)
            {
                continue;
            }

            foreach(var child in EvaluatedChildren(node))
            {
                pending.Push(child);
            }
        }
    }

    // A simple assignment calls only the setter. Its receiver and index remain reads.
    internal static IEnumerable<object> EvaluatedChildren(object node)
    {
        return node is AssignmentExpression { IsCoalescing: false } assignment
            ? BodyWalker.ChildrenOf(assignment.Target).Append(assignment.Value)
            : BodyWalker.ChildrenOf(node);
    }
}