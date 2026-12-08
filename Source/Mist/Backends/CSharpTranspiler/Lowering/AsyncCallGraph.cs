using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class AsyncCallGraph
{
    private readonly Dictionary<object, HashSet<object>> callers = [];

    public HashSet<object> Promoted { get; } = [];
    public HashSet<object> ThroughSpecial { get; } = [];

    public HashSet<object> AccessorContracts { get; } = [];

    public AsyncCallGraph(Model model)
    {
        foreach(var dropping in model.TaskDrops.Dropping)
        {
            if(Eligible(dropping))
            {
                _ = Promoted.Add(AsyncPromotion.Declaration(dropping));
            }
        }

        foreach(var caller in model.TaskDrops.Callers)
        {
            foreach(var callee in model.TaskDrops.CalleesOf(caller))
            {
                Register(callee, caller);
            }
        }

        foreach(var source in SourceBodies.Of(model))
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
        }

        Close(Promoted);
        ThroughSpecial.UnionWith(Promoted.Where(member => member is Constructor or PropertyAccessor));
        Close(ThroughSpecial);
        if(Promoted.Any(member => member is PropertyAccessor))
        {
            foreach(var type in SourceTypes.Of(model).OfType<ConcreteType>())
            {
                AccessorContracts.UnionWith(ContextCalls.PropertyAnswers(type, model.TypeInterner).Select(answer => answer.Member.Member));
            }
        }
    }

    private static bool Eligible(object member)
    {
        return member is not Method { Modifiers.IsAsync: true } and not Method { DeclaringType: AbstractType };
    }

    private void Register(object? called, object caller)
    {
        if(called is null || !Eligible(caller))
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

    private void Scan(object root, object caller)
    {
        if(caller is Constructor constructor)
        {
            Register(AsyncConstruction.Chained(constructor), caller);
        }

        if(root is Block body && Eligible(caller)
            && DropInsertion.ReleasedBindings(body).Any(binding => DropInsertion.IsAwaitable(binding.Local.Type)))
        {
            _ = Promoted.Add(caller);
        }

        foreach(var node in OwnNodes(root))
        {
            switch(node)
            {
                case LocalFunctionStatement local:
                    Scan(local.Body, local.Function);
                    break;
                case NewExpression creation:
                    Register(creation.Constructor, caller);
                    break;
                case InvocationExpression call when caller is Constructor or PropertyAccessor:
                    Register(call.Method, caller);
                    if(TaskResult.Dropped(call) is not null)
                    {
                        _ = Promoted.Add(caller);
                    }

                    break;
                case Expression expression:
                    Register(AsyncAccessors.Called(expression), caller);
                    break;
            }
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

    internal static IEnumerable<object> OwnNodes(object root)
    {
        var pending = new Stack<object>();
        pending.Push(root);
        while(pending.TryPop(out var node))
        {
            yield return node;
            if(node is LambdaExpression or AsyncExpression { IsLift: true } or AsyncBlockExpression or LocalFunctionStatement)
            {
                continue;
            }

            // A simple assignment calls only the setter. Its receiver and index remain reads.
            var children = node is AssignmentExpression { IsCoalescing: false } assignment
                ? BodyWalker.ChildrenOf(assignment.Target).Append(assignment.Value)
                : BodyWalker.ChildrenOf(node);
            foreach(var child in children)
            {
                pending.Push(child);
            }
        }
    }
}