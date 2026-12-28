using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using LocalSources = Mist.ProgramAnalysis.FunctionValueUses.LocalSources;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class MemberWaits
{
    private readonly FlowGraphs flowGraphs;
    private readonly Func<WaitMember, WaitMember, bool>? sharesBody;

    private sealed class Node
    {
        public bool Waiting { get; set; }
        public List<Node> Callers { get; } = [];

        public void Needs(Node target)
        {
            target.Callers.Add(this);
        }
    }

    private readonly Dictionary<WaitMember, Node> members = [];
    private readonly Dictionary<IMistType, Node> functions = new(Defaultability.ClosingComparer);
    private readonly Queue<WaitMember> pending = new();
    private readonly Queue<Node> seeds = new();

    private MemberWaits(FlowGraphs flowGraphs, Func<WaitMember, WaitMember, bool>? sharesBody)
    {
        this.flowGraphs = flowGraphs;
        this.sharesBody = sharesBody;
    }

    public static MemberWaits Analyze(FlowGraphs flowGraphs, IEnumerable<WaitMember> roots, Func<WaitMember, WaitMember, bool>? sharesBody = null)
    {
        var result = new MemberWaits(flowGraphs, sharesBody);
        foreach(var member in roots)
        {
            _ = result.Require(member);
        }

        while(result.pending.TryDequeue(out var member))
        {
            result.Read(member, result.members[member]);
        }

        while(result.seeds.TryDequeue(out var node))
        {
            if(!node.Waiting)
            {
                node.Waiting = true;
                node.Callers.ForEach(result.seeds.Enqueue);
            }
        }

        return result;
    }

    public IEnumerable<IMistType> WaitingTypes => functions.Where(pair => pair.Value.Waiting).Select(pair => pair.Key);

    public bool Waits(WaitMember member)
    {
        return CanWait(member) || (DeclaredAsync(member) && members.ContainsKey(member));
    }

    public bool CanWait(WaitMember member)
    {
        return members.GetValueOrDefault(member)?.Waiting == true;
    }

    public bool Suspends(WaitMember member)
    {
        return !DeclaredAsync(member) && CanWait(member);
    }

    public bool Suspends(IMistType function)
    {
        return functions.GetValueOrDefault(function)?.Waiting == true;
    }

    public bool Waits(WaitMember owner, object origin, IMistType? type)
    {
        return (type is not null && Suspends(type)) || Waits(owner with { Declaration = origin });
    }

    private static bool DeclaredAsync(WaitMember member)
    {
        return member.Declaration is Method { Modifiers.IsAsync: true } or LambdaExpression { IsAsync: true };
    }

    private Node Require(WaitMember member)
    {
        if(!members.TryGetValue(member, out var node))
        {
            node = new Node();
            members.Add(member, node);
            pending.Enqueue(member);
        }

        return node;
    }

    private Node Function(IMistType type)
    {
        return Slot(functions, type);
    }

    private void Read(WaitMember member, Node node)
    {
        if(member.IsRelease)
        {
            Release(member, node);
            return;
        }

        if(member.Declaration is Constructor constructor)
        {
            var content = new FlowContent(flowGraphs.Clones, member.Closing);
            foreach(var run in content.Of(constructor).Runs)
            {
                Follow(member, node, content, run, null);
            }
        }
        else if(member.Declaration is ConcreteType type && ConstructionCalls.ChainedOf(type) is { } chained)
        {
            var parent = type.BaseType is { } baseType ? member.Closing.Apply(baseType, null) : null;
            node.Needs(Require(new WaitMember(chained, parent, TypeSubstitution.ForReceiver(parent as ConstructedType))));
        }

        foreach(var root in Roots(member.Declaration))
        {
            ReadBody(member, node, root);
        }
    }

    internal static IEnumerable<object> Roots(object declaration)
    {
        return declaration switch
        {
            Constructor constructor => constructor.ChainArgumentsList.Concat(PurityInference.InstanceInitializers(constructor))
                .Cast<object>().Concat(constructor.Body is { } body ? [body] : []),
            ConcreteType type => PurityInference.ImplicitConstructorInitializers(type),
            Method { Body: { } body } => [body],
            PropertyAccessor { Body: { } body } => [body],
            PropertyAccessor { ExpressionBody: { } value } => [value],
            DefaultBlock block => Defaults(block.Entries),
            LambdaExpression { Body: { } body } => [body],
            LambdaExpression { Result: { } value } => [value],
            AsyncBlockExpression block => [block.Body],
            AsyncExpression lift => [lift.Operand],
            FunctionReferenceExpression => [],
            Block block => [block],
            Expression expression => [expression],
            _ => [],
        };
    }

    private static IEnumerable<Expression> Defaults(IReadOnlyList<DefaultEntry> entries)
    {
        return entries.SelectMany(entry => entry is DefaultValueEntry value ? [value.Value] : Defaults(((DefaultBindingEntry)entry).NestedEntries));
    }

    private void ReadBody(WaitMember member, Node node, object root)
    {
        var graph = flowGraphs.GraphOf(root);
        var content = new FlowContent(flowGraphs.Clones, graph, member.Closing);
        var steps = graph.ReachableBlocks().SelectMany(block => block.Steps).ToArray();
        // The shared graph inlines a lifted operand. Its execution belongs to the started work.
        var lifted = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var step in steps)
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: AsyncExpression { IsLift: true } lift })
            {
                lifted.UnionWith(BodyWalker.DescendantsAndSelf(lift.Operand));
            }
        }

        var method = member.Declaration as Method;
        var plan = LocalLifetimes.Plan(flowGraphs, root, method?.Body == root ? method : null, method?.DeclaringType as ConcreteType, graph);
        if(method?.Body == root)
        {
            Entry(node, member, method, plan);
        }

        var sources = new LocalSources(flowGraphs, root);
        foreach(var step in steps)
        {
            if(lifted.Contains(step.Node))
            {
                continue;
            }

            if(step.Kind == FlowStepKind.Evaluate)
            {
                switch(step.Node)
                {
                    case LambdaExpression lambda:
                        _ = Make(member, lambda);
                        break;
                    case AsyncExpression { IsLift: true } or AsyncBlockExpression:
                        _ = Require(member with { Declaration = step.Node });
                        break;
                }
            }

            var effects = step.Content(content);
            foreach(var run in effects.Runs)
            {
                Follow(member, node, content, run, sources);
            }

            Transfers(member, node, step, effects, sources);

            Exits(node, member, step, plan);
        }
    }

    private Node Make(WaitMember owner, Expression expression)
    {
        var body = owner with { Declaration = expression };
        var function = Require(body);
        if(!DeclaredAsync(body))
        {
            Function(owner.Closing.Apply(expression.Type, null)).Needs(function);
        }

        return function;
    }

    private void Follow(WaitMember owner, Node node, FlowContent content, MemberRun run, LocalSources? sources)
    {
        switch(run.Kind)
        {
            case RunKind.Wait:
                seeds.Enqueue(node);
                return;
            case RunKind.Indirect:
            case RunKind.Caught:
                var callable = (Expression)run.Receiver.Source!;
                Invocation(owner, node, run.Site, callable, sources);
                return;
            case RunKind.Drop when run.Receiver.Source is ForEachStatement { GetEnumerator: { } get }:
                node.Needs(Require(WaitMember.Release(owner.Closing.Apply(get.ReturnType, null))));
                return;
            case RunKind.Deferred:
                node = Make(owner, (Expression)run.Site);
                break;
        }

        if(content.TargetOf(run, owner) is { } target)
        {
            var callee = Require(sharesBody?.Invoke(owner, target) == true ? owner : target);
            Arguments(owner, target, run, sources);
            if(!DeclaredAsync(target))
            {
                node.Needs(callee);
            }
        }
    }
}