using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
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
/// the lender, and a pattern variable that does not move its scrutinee lends what the scrutinee is rooted at. Where that
/// release cannot complete it -- a <c>with</c> block's binding, a lender or holder declared where no scope here places it, or
/// a holder declared without a value that nothing guards, which C# cannot read where the lender is released -- the producer
/// is settled where it stands instead.
/// C# gives an async method no by-reference parameter, so what an async member takes by reference it takes through a cell or
/// by value, as <see cref="Cells"/> decides. Decided once per compile from the finished model, because a parameter carries
/// no owner and a call no enclosing body.
/// </summary>
internal static class PendingTasks
{
    [ThreadStatic]
    private static Decisions? entered;

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(AsyncPromotion.Methods(model), SourceBodies.Of(model).Select(root => (root.Root, (IMistType?)root.Owner)), model.Clones);
    }

    public static IDisposable Enter(IEnumerable<Method> methods, IEnumerable<(object Root, IMistType? Owner)> roots, CloneDerivation clones)
    {
        var previous = entered;
        entered = Decide(methods, roots, clones);
        return new Scope(previous);
    }

    public static bool Settles(Expression expression)
    {
        return entered is { } decided && (decided.Settled.Contains(expression)
            || (decided.Unguarded.TryGetValue(expression, out var holders) && holders.Exists(holder => LifetimeLowering.FlagOf(holder) is null)));
    }

    public static bool SettlesIn(object body)
    {
        return entered is { } decided && decided.Settled.Count > 0 && Own(body).Any(decided.Settled.Contains);
    }

    public static bool ByValue(Parameter parameter)
    {
        return entered is { } decided && (decided.ByValue.Contains(parameter) || (parameter.DeclarationNode is { } node && decided.ByValue.Contains(node)));
    }

    public static bool InCell(Parameter parameter)
    {
        return entered is { } decided && (decided.Celled.Contains(parameter) || (parameter.DeclarationNode is { } node && decided.Celled.Contains(node)));
    }

    public static bool CellsThis(Method method)
    {
        return entered is { } decided && decided.CellThis.Contains(method.SourceDeclaration ?? method);
    }

    public static IReadOnlyList<LocalVariable> HoldersOf(object lender)
    {
        return entered is { } decided && decided.Holders.TryGetValue(lender, out var holders) ? holders : [];
    }

    public static bool IsAssigned(LocalVariable holder)
    {
        return holder.Parameter is not null || (entered is { } decided && decided.Assigned.Contains(holder));
    }

    private sealed record Decisions(
        HashSet<object> Settled, HashSet<object> ByValue, Dictionary<object, List<LocalVariable>> Holders, HashSet<LocalVariable> Assigned,
        Dictionary<Expression, List<LocalVariable>> Unguarded, HashSet<object> Celled, HashSet<Method> CellThis);

    private readonly record struct Declared(object Container, int Index);

    private static Decisions Decide(IEnumerable<Method> methods, IEnumerable<(object Root, IMistType? Owner)> roots, CloneDerivation clones)
    {
        var decided = new Decisions(new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance),
            new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance), new(ReferenceEqualityComparer.Instance),
            new(ReferenceEqualityComparer.Instance));
        var tiers = new ThisTiers();

        foreach(var method in methods.Where(method => method.Modifiers.IsAsync))
        {
            Mark(decided.ByValue, Cells.ByValue(method, clones));
            Mark(decided.Celled, Cells.Of(method, clones));
            _ = Cells.HoldsThis(method, tiers, clones) && decided.CellThis.Add(method.SourceDeclaration ?? method);
        }

        foreach(var (root, owner) in roots)
        {
            var parents = OwnershipAnalyzer.Parents(root);
            var scopes = Scopes(root, decided.Assigned);
            var installed = Installed(root, scopes);
            var leased = Leased(root);
            var canonical = new Dictionary<Parameter, LocalVariable>(ReferenceEqualityComparer.Instance);
            LocalVariable canonicalOf(LocalVariable local)
            {
                return local.Parameter is not { } parameter ? local : canonical.TryGetValue(parameter, out var first) ? first : canonical[parameter] = local;
            }

            var moves = Moves(root, parents, canonicalOf);

            foreach(var producer in BodyWalker.DescendantsAndSelf(root).OfType<Expression>().Where(Producers.Is))
            {
                var lent = PendingLoans.Operands(producer, tiers, owner, parents);
                if(lent.Count == 0)
                {
                    continue;
                }

                var home = TaskHomes.Of(producer, parents);
                if(home is { Kind: TaskHomeKind.Now } && ReferenceEquals(home.At, producer))
                {
                    _ = decided.Settled.Add(producer);
                }
                else if(home is { Kind: TaskHomeKind.Holder, Holder: { } holder })
                {
                    foreach(var reached in Reached(canonicalOf(holder), moves).Where(reached => !TaskHomes.IsLinear(reached.Type)))
                    {
                        Hold(decided, producer, reached, lent, scopes, installed, leased, parents);
                    }
                }
            }
        }

        return decided;
    }

    private static void Mark(HashSet<object> set, IEnumerable<Parameter> parameters)
    {
        foreach(var parameter in parameters)
        {
            _ = set.Add(parameter);
            _ = parameter.DeclarationNode is { } node && set.Add(node);
        }
    }

    private static void Hold(Decisions decided, Expression producer, LocalVariable holder, IReadOnlyList<PendingOperand> lent, Dictionary<LocalVariable, Declared> scopes,
        Dictionary<LocalVariable, Declared> installed, Dictionary<LocalVariable, Expression?> leased, IReadOnlyDictionary<object, object> parents)
    {
        foreach(var operand in lent)
        {
            if(operand.Operand is { } lease && FlowGraphs.Shared.Reads.HoldsForItsCall(lease))
            {
                continue;
            }

            if(PendingLoans.Temporary(operand.Operand) is { } scope)
            {
                _ = !Within(holder, scope.Body, scopes, parents) && decided.Settled.Add(producer);
                continue;
            }

            if(operand.Operand is not { } lending || Lender(lending, leased) is not { } lender)
            {
                continue;
            }

            if(!Placed(holder, scopes) || !Placed(lender, installed))
            {
                _ = decided.Settled.Add(producer);
            }
            else if(installed.ContainsKey(lender) && !scopes.ContainsKey(lender))
            {
                _ = Outlives(holder, lender, installed, parents) && decided.Settled.Add(producer);
            }
            else if(Outlives(holder, lender, scopes, parents))
            {
                var key = lender.Parameter ?? (object)lender;
                var holders = decided.Holders.TryGetValue(key, out var known) ? known : decided.Holders[key] = [];
                if(!holders.Contains(holder))
                {
                    holders.Add(holder);
                }

                if(holder.Parameter is null && !decided.Assigned.Contains(holder))
                {
                    var unguarded = decided.Unguarded.TryGetValue(producer, out var found) ? found : decided.Unguarded[producer] = [];
                    unguarded.Add(holder);
                }
            }
        }
    }

    private static bool Within(LocalVariable holder, Block body, Dictionary<LocalVariable, Declared> scopes, IReadOnlyDictionary<object, object> parents)
    {
        if(holder.Parameter is not null || !scopes.TryGetValue(holder, out var held))
        {
            return false;
        }

        for(var node = held.Container; ; node = parents[node])
        {
            if(ReferenceEquals(node, body))
            {
                return true;
            }

            if(!parents.ContainsKey(node))
            {
                return false;
            }
        }
    }

    private static bool Placed(LocalVariable local, Dictionary<LocalVariable, Declared> scopes)
    {
        return local.Parameter is not null || scopes.ContainsKey(local);
    }

    private static LocalVariable? Lender(Expression lending, Dictionary<LocalVariable, Expression?> leased)
    {
        var lender = Root(lending);

        for(var steps = 0; lender is not null && steps < leased.Count && leased.TryGetValue(lender, out var scrutinee); steps++)
        {
            if(scrutinee is null || Root(scrutinee) is not { } owner)
            {
                return lender;
            }

            lender = owner;
        }

        return lender;
    }

    private static bool Outlives(LocalVariable holder, LocalVariable lender, Dictionary<LocalVariable, Declared> scopes, IReadOnlyDictionary<object, object> parents)
    {
        if(holder.Parameter is not null)
        {
            return !ReferenceEquals(holder, lender);
        }

        if(lender.Parameter is not null || !scopes.TryGetValue(holder, out var held) || !scopes.TryGetValue(lender, out var lends))
        {
            return false;
        }

        if(ReferenceEquals(held.Container, lends.Container))
        {
            return held.Index < lends.Index;
        }

        for(var node = lends.Container; parents.TryGetValue(node, out var parent); node = parent)
        {
            if(ReferenceEquals(parent, held.Container))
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

        return current is LocalReferenceExpression { Local: { IsRef: false } local } ? local : null;
    }

    private static Dictionary<LocalVariable, Declared> Scopes(object root, HashSet<LocalVariable> assigned)
    {
        var found = new Dictionary<LocalVariable, Declared>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is ForStatement { Initializer: LocalDeclarationStatement initializer } loop)
            {
                found[initializer.Local] = new Declared(loop, -1);
                _ = initializer.Initializer is not null && assigned.Add(initializer.Local);
            }

            if(node is IfStatement { Condition: var condition, ThenBranch: var then })
            {
                foreach(var binding in PatternBindings.Sites(BodyWalker.DescendantsAndSelf(condition)).Where(site => site.Moves).Select(site => site.Binding))
                {
                    found[binding] = new Declared(then, -1);
                }
            }

            if(node is not Block block)
            {
                continue;
            }

            for(var i = 0; i < block.Statements.Count; i++)
            {
                if(block.Statements[i] is LocalDeclarationStatement declaration)
                {
                    found[declaration.Local] = new Declared(block, i);
                    _ = declaration.Initializer is not null && assigned.Add(declaration.Local);
                }
                else if(block.Statements[i] is TupleDeconstructionStatement split)
                {
                    foreach(var target in split.Targets)
                    {
                        found[target] = new Declared(block, i);
                        _ = assigned.Add(target);
                    }
                }
            }
        }

        return found;
    }

    private static Dictionary<LocalVariable, Expression?> Leased(object root)
    {
        var found = new Dictionary<LocalVariable, Expression?>(ReferenceEqualityComparer.Instance);

        foreach(var test in PatternBindings.Sites(BodyWalker.DescendantsAndSelf(root)).GroupBy(site => site.Test, ReferenceEqualityComparer.Instance))
        {
            var moves = test.Any(site => site.Moves);
            foreach(var site in test.Where(site => !site.Moves))
            {
                found[site.Binding] = moves ? null : site.Scrutinee;
            }
        }

        return found;
    }

    private static Dictionary<LocalVariable, Declared> Installed(object root, Dictionary<LocalVariable, Declared> scopes)
    {
        var found = new Dictionary<LocalVariable, Declared>(scopes, ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is WithBlockStatement { Binding: { } binding } installing)
            {
                found[binding] = new Declared(installing.Body, -1);
            }
        }

        return found;
    }

    private static Dictionary<LocalVariable, List<LocalVariable>> Moves(object root, IReadOnlyDictionary<object, object> parents, Func<LocalVariable, LocalVariable> canonical)
    {
        var moves = new Dictionary<LocalVariable, List<LocalVariable>>(ReferenceEqualityComparer.Instance);

        void move(LocalVariable from, LocalVariable to)
        {
            var targets = moves.TryGetValue(canonical(from), out var known) ? known : moves[canonical(from)] = [];
            targets.Add(canonical(to));
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            if(node is LocalReferenceExpression { Local: { IsRef: false } read } reference && TaskResult.Awaits(read.Type)
                && TaskHomes.Of(reference, parents) is { Kind: TaskHomeKind.Holder, Holder: { } to } && !ReferenceEquals(to, read))
            {
                move(read, to);
            }
            else if(node is SwapExpression { Left: LocalReferenceExpression { Local: var left }, Right: LocalReferenceExpression { Local: var right } } && TaskResult.Awaits(left.Type))
            {
                move(left, right);
                move(right, left);
            }
        }

        return moves;
    }

    private static IEnumerable<LocalVariable> Reached(LocalVariable holder, Dictionary<LocalVariable, List<LocalVariable>> moves)
    {
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { holder };
        var pending = new Stack<LocalVariable>([holder]);

        while(pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;

            foreach(var next in moves.GetValueOrDefault(current) ?? [])
            {
                if(seen.Add(next))
                {
                    pending.Push(next);
                }
            }
        }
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