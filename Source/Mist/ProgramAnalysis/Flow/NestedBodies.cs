using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class NestedBodies
{
    private readonly Dictionary<object, FunctionUse> uses = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, NestedCapture> captures = new(ReferenceEqualityComparer.Instance);

    public static NestedBodies Of(object root, CompoundAssignments compounds)
    {
        return new NestedBodies(BodyWalker.DescendantsAndSelf(root).ToList(), compounds);
    }

    private NestedBodies(IReadOnlyList<object> nodes, CompoundAssignments compounds)
    {
        Nodes = nodes;
        var closures = nodes.Where(node => BodyWalker.NestedScope(node) is not null || node is AsyncExpression).ToList();
        Functions = closures.OfType<LocalFunctionStatement>().Distinct().ToList();
        if(closures.Count == 0)
        {
            return;
        }

        var receivers = nodes.OfType<InvocationExpression>().Select(call => call.Receiver).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in nodes)
        {
            if(FunctionUse.Of(node, receivers) is { } use)
            {
                uses[node] = use;
            }
        }

        foreach(var node in closures)
        {
            var (parameters, inside) = Captures.Of(node);
            captures[node] = new NestedCapture(node, parameters, inside, inside.Where(uses.ContainsKey).Select(site => uses[site]).ToList(), compounds);
        }
    }

    public IReadOnlyList<object> Nodes { get; }
    public IReadOnlyList<LocalFunctionStatement> Functions { get; }
    public IEnumerable<NestedCapture> Closures => captures.Values;

    public IEnumerable<NestedCapture> Scopes => Closures.Where(capture => capture.Node is not AsyncExpression);

    public IEnumerable<Method> HandedOn => uses.Values.Select(use => use.HandedOn).OfType<Method>();

    public NestedCapture this[object node] => captures[node];

    public FunctionUse At(object site)
    {
        return uses.GetValueOrDefault(site);
    }
}

internal sealed class NestedCapture
{
    public NestedCapture(object node, IEnumerable<LocalVariable> parameters, IReadOnlyList<object> inside, IReadOnlyList<FunctionUse> uses, CompoundAssignments compounds)
    {
        Node = node;
        Parameters = parameters;
        Inside = inside;
        Calls = uses.Select(use => use.Selected).OfType<Method>().ToList();
        var entered = new HashSet<Method>(uses.Select(use => FunctionUse.Declaration(use.Entered)).OfType<Method>(), ReferenceEqualityComparer.Instance);
        entered.ExceptWith(inside.OfType<LocalFunctionStatement>().Select(function => function.Function));
        ExternalCalls = entered;
        Own = Captures.OwnNames(parameters, inside);
        Reads = Captures.Outer(Own, inside).ToList();
        Stores = node is AsyncExpression ? [] : inside.SelectMany(site => WriteEffects.Captured(site, compounds)).ToList();
        Writes = Captured(Stores.Select(store => store.Target)).ToList();
    }

    public object Node { get; }
    public Method? Function => (Node as LocalFunctionStatement)?.Function;
    public IEnumerable<LocalVariable> Parameters { get; }
    public IReadOnlyList<object> Inside { get; }
    public IReadOnlyList<Method> Calls { get; }
    public IReadOnlySet<Method> ExternalCalls { get; }
    public IReadOnlySet<LocalVariable> Own { get; }
    public IReadOnlyList<LocalVariable> Reads { get; }
    public IReadOnlyList<(Expression Target, Expression? Value)> Stores { get; }
    public IReadOnlyList<object> Writes { get; }

    public IEnumerable<object> Captured(IEnumerable<Expression> targets)
    {
        return targets.Select(target => SourcePlace.Of(target).Referenced).OfType<object>().Where(place => place is not LocalVariable local || !Own.Contains(local));
    }
}

internal readonly record struct FunctionUse(Method? Selected, Method? Entered, Method? Reference, Method? HandedOn)
{
    // A closing selects its declaration for writes, but a launch still names the exact method at the call or conversion.
    public static FunctionUse? Of(object node, IReadOnlySet<object> receivers)
    {
        return node switch
        {
            InvocationExpression call => new(Declaration(call.Method), CallTarget.NamedLocal(call), null, null),
            FunctionReferenceExpression value => new(null, CallTarget.NamedLocal(value), null, Declaration(value.Method)),
            MethodReferenceExpression reference => new(null, null, Declaration(reference.Method), receivers.Contains(reference) ? null : Declaration(reference.Method)),
            _ => null,
        };
    }

    public static Method? Declaration(Method? method)
    {
        return method?.SourceDeclaration ?? method;
    }
}