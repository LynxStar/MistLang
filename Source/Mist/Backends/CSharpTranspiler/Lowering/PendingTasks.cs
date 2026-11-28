using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// How C# keeps ownership-v3 Requirement 12.2. A producer a sync context does not await, because the position wants its
/// task, still ends its leases with the call, so it is settled there and its finished task is what the position gets. A
/// relevant task still holding a loan when its lender leaves scope is completed first, since the lease ends no later than
/// the lender. A <c>readonly ref</c> owned value an async member takes is passed by value: C# gives an async method no
/// by-reference parameter, and the lender stays copied until the task completes, so the value cannot change under it.
/// Decided once per compile from the finished model, because a parameter carries no owner and a call no enclosing body.
/// </summary>
internal static class PendingTasks
{
    [ThreadStatic]
    private static Decisions? entered;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(AsyncPromotion.Methods(model), SourceBodies.Of(model).Select(root => root.Root), model.Clones);
    }

    public static IDisposable Enter(IEnumerable<Method> methods, IEnumerable<object> roots, CloneDerivation clones)
    {
        var previous = entered;
        entered = Decide(methods, roots, clones);
        return new Scope(previous);
    }

    public static bool Settles(Expression expression)
    {
        return entered is { } decided && decided.Settled.Contains(expression);
    }

    public static bool SettlesIn(object body)
    {
        return entered is { } decided && decided.Settled.Count > 0 && Own(body).Any(decided.Settled.Contains);
    }

    public static bool ByValue(Parameter parameter)
    {
        return entered is { } decided && (decided.ByValue.Contains(parameter) || (parameter.DeclarationNode is { } node && decided.ByValue.Contains(node)));
    }

    public static IReadOnlyList<LocalVariable> HoldersOf(LocalVariable lender)
    {
        return entered is { } decided && decided.Holders.TryGetValue(lender, out var holders) ? holders : [];
    }

    private sealed record Decisions(HashSet<object> Settled, HashSet<object> ByValue, Dictionary<LocalVariable, List<LocalVariable>> Holders);

    private static Decisions Decide(IEnumerable<Method> methods, IEnumerable<object> roots, CloneDerivation clones)
    {
        var decided = new Decisions(new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance));
        var tiers = new ThisTiers();

        foreach(var method in methods.Where(method => method.Modifiers.IsAsync))
        {
            foreach(var parameter in method.ParametersList.Where(parameter => parameter.Modifier is { IsRef: true, IsReadonly: true } && OwnedTypes.IsOwnedValue(parameter.Type, clones)))
            {
                _ = decided.ByValue.Add(parameter);
                _ = parameter.DeclarationNode is { } node && decided.ByValue.Add(node);
            }
        }

        foreach(var root in roots)
        {
            var parents = OwnershipAnalyzer.Parents(root);
            var blocks = Blocks(root);

            foreach(var producer in BodyWalker.DescendantsAndSelf(root).OfType<Expression>().Where(Producers.Is))
            {
                var lent = PendingLoans.Operands(producer, tiers);
                if(lent.Count == 0)
                {
                    continue;
                }

                var home = TaskHomes.Of(producer, parents);
                if(home is { Kind: TaskHomeKind.Now } && ReferenceEquals(home.At, producer))
                {
                    _ = decided.Settled.Add(producer);
                }
                else if(home is { Kind: TaskHomeKind.Holder, Holder: { } holder } && !TaskHomes.IsLinear(holder.Type))
                {
                    Hold(decided, holder, lent, blocks, parents);
                }
            }
        }

        return decided;
    }

    private static void Hold(Decisions decided, LocalVariable holder, IReadOnlyList<PendingOperand> lent, Dictionary<LocalVariable, (Block Block, int Index, bool Initialized)> blocks,
        IReadOnlyDictionary<object, object> parents)
    {
        if(!blocks.TryGetValue(holder, out var held) || !held.Initialized)
        {
            return;
        }

        foreach(var operand in lent)
        {
            if(operand.Operand is { } lending && Root(lending) is { } lender && blocks.TryGetValue(lender, out var lends) && Outlives(held, lends, parents))
            {
                var holders = decided.Holders.TryGetValue(lender, out var known) ? known : decided.Holders[lender] = [];
                if(!holders.Contains(holder))
                {
                    holders.Add(holder);
                }
            }
        }
    }

    private static bool Outlives((Block Block, int Index, bool Initialized) holder, (Block Block, int Index, bool Initialized) lender, IReadOnlyDictionary<object, object> parents)
    {
        if(ReferenceEquals(holder.Block, lender.Block))
        {
            return holder.Index < lender.Index;
        }

        for(object node = lender.Block; parents.TryGetValue(node, out var parent); node = parent)
        {
            if(ReferenceEquals(parent, holder.Block))
            {
                return true;
            }
        }

        return false;
    }

    private static LocalVariable? Root(Expression operand)
    {
        var current = OwnershipAnalyzer.Unwrapped(operand);

        while(current is MemberAccessExpression { Receiver: var receiver })
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        return current is LocalReferenceExpression { Local: { IsRef: false, Parameter: null } local } ? local : null;
    }

    private static Dictionary<LocalVariable, (Block Block, int Index, bool Initialized)> Blocks(object root)
    {
        var found = new Dictionary<LocalVariable, (Block, int, bool)>(ReferenceEqualityComparer.Instance);

        foreach(var block in BodyWalker.DescendantsAndSelf(root).OfType<Block>())
        {
            for(var i = 0; i < block.Statements.Count; i++)
            {
                if(block.Statements[i] is LocalDeclarationStatement declaration)
                {
                    found[declaration.Local] = (block, i, declaration.Initializer is not null);
                }
            }
        }

        return found;
    }

    private static IEnumerable<object> Own(object body)
    {
        var pending = new Stack<object>([body]);

        while(pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;

            foreach(var child in BodyWalker.ChildrenOf(node).Where(child => child is not (LambdaExpression or LocalFunctionStatement or AsyncBlockExpression)))
            {
                pending.Push(child);
            }
        }
    }

    private sealed class Scope(Decisions? previous) : IDisposable
    {
        public void Dispose()
        {
            entered = previous;
        }
    }
}