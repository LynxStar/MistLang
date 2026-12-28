using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

internal static partial class CloneDispatch
{
    private static CallableReachability? PruneCallableSites(FlowGraphs flowGraphs, List<(object Node, Scope? Scope)> nodes, List<MemberClosing> closings,
        Dictionary<FunctionReferenceExpression, SourceRoot> groups, HashSet<SourceRoot> nestedBodies,
        List<(Expression Site, SourceRoot Body)> callableUses, HashSet<object> getterRoots,
        Func<object, bool> active, bool includeEscapes)
    {
        if(groups.Count == 0 && nestedBodies.Count == 0)
        {
            return null;
        }

        var trackedGetters = new HashSet<object>(getterRoots, ReferenceEqualityComparer.Instance);
        var recorded = closings.Select(closing => (closing.Target, closing.Node)).ToHashSet();
        var roots = groups.Where(pair => recorded.Contains((pair.Key.Method.Scope, pair.Key.Node))
                || pair.Key.Method.DeclaringType is AbstractType || CloneCalls.IsSlot(pair.Key.Method)
                || ((pair.Key.Method.SourceDeclaration ?? pair.Key.Method).Body is { } target && !active(target))
                || (InitializationCalls.StaticCall(pair.Key.Method, pair.Key.Receiver) is { Type: { } type } && new TypeInitializer(type).IsPrecise))
            .Select(pair => pair.Value).Union(nestedBodies).Where(body => active(body.Root));
        var abstractTargets = AbstractTargets(flowGraphs.Clones, nodes, closings);
        foreach(var pattern in nodes.Select(entry => entry.Node).OfType<PropertyPattern>())
        {
            foreach(var part in pattern.Subpatterns)
            {
                if(CallableGetter.RootOf(PatternCalls.GetterOf(part)?.Getter) is { } root)
                {
                    _ = trackedGetters.Remove(root);
                }

                foreach(var site in abstractTargets[part.Node])
                {
                    if(CallableGetter.RootOf(site.Target as PropertyAccessor) is { } abstractRoot)
                    {
                        _ = trackedGetters.Remove(abstractRoot);
                    }
                }
            }
        }

        var bindings = new CallableBindings(closings, abstractTargets);
        var callers = callableUses.Where(use => active(use.Body.Root))
            .SelectMany(use => bindings.Callees(use.Site).Select(root => (Root: root, use.Body)))
            .ToLookup(pair => pair.Root, pair => pair.Body, ReferenceEqualityComparer.Instance);
        var reachability = FunctionValueUses.FindReachability(flowGraphs, roots, callers, bindings.Targets, bindings.Getters, trackedGetters, includeEscapes);
        var reached = new CallableReachability(reachability, nestedBodies);
        var groupsBySite = groups.Keys.ToLookup(group => (group.Method.Scope, group.Node));

        _ = nodes.RemoveAll(entry => !reached.Contains(entry.Node));
        var viable = closings.SelectMany(closing =>
        {
            var groups = groupsBySite[(closing.Target, closing.Node)];
            var environments = groups.Any() ? groups.SelectMany(reached.At) : reached.AtSyntax(closing.Node);
            return environments.Distinct().Select(environment =>
                closing with { Substitution = bindings.Close(closing.Substitution, environment) });
        }).ToArray();
        closings.Clear();
        closings.AddRange(viable);
        return reached;
    }

    private static ILookup<SyntaxNode, ClosingSite> AbstractTargets(CloneDerivation clones, List<(object Node, Scope? Scope)> nodes, List<MemberClosing> closings)
    {
        var calls = new List<AbstractCall>();
        foreach(var (node, scope) in nodes)
        {
            switch(node)
            {
                case InvocationExpression { Method: { } method } call when CallReceiver(call) is { } receiver:
                    AddAbstractCall(method, receiver, call.Node, DeclarationScope(scope), calls);
                    break;
                case FunctionReferenceExpression { Method: { } method, Receiver: { } receiver } group:
                    AddAbstractCall(method, receiver.Type, group.Node, DeclarationScope(scope), calls);
                    break;
                case MemberAccessExpression access when CallableGetter.Of(access) is { Member: Property property }:
                    AddAbstractCall(property, BoundReceiver(access), access.Node, DeclarationScope(scope), calls);
                    break;
                case IndexExpression index when CallableGetter.Of(index) is { Member: Indexer slot }:
                    AddAbstractCall(slot, index.Receiver.Type, index.Node, DeclarationScope(scope), calls);
                    break;
                case PropertyPattern pattern:
                    foreach(var part in pattern.Subpatterns)
                    {
                        if(PatternCalls.GetterOf(part) is { } tested)
                        {
                            AddAbstractCall(tested, pattern.NarrowedType, part.Node, DeclarationScope(scope), calls);
                        }
                    }

                    break;
            }
        }

        var values = nodes.Where(entry => entry.Node is Expression expression && IsConcreteValue(expression))
            .Select(entry => (ValueType(((Expression)entry.Node).Type), (object?)DeclarationScope(entry.Scope))).ToHashSet();
        return AbstractClosings(clones, calls, values, closings).ToLookup(site => site.Dispatch!.Call.Node);
    }

    private sealed class CallableReachability
    {
        private readonly Dictionary<object, object> enclosingRoots = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<SyntaxNode, object> syntaxRoots = new(ReferenceEqualityComparer.Instance);
        private readonly ILookup<FunctionReferenceExpression, TypeSubstitution> groups;
        private readonly ILookup<object, TypeSubstitution> bodies;

        public bool SawEscape { get; }

        public CallableReachability(FunctionValueUses.Reachability reachability, IEnumerable<SourceRoot> nestedBodies)
        {
            SawEscape = reachability.SawEscape;
            groups = reachability.Invoked.Union(reachability.Escaped).ToLookup(use => use.Group, use => use.Closing);
            bodies = reachability.Bodies;
            foreach(var body in nestedBodies)
            {
                var nested = BodyWalker.DescendantsAndSelf(body.Root, (object?)null, (node, enclosing) => NestedRoot(node) ?? enclosing);
                foreach(var (node, root) in nested)
                {
                    if(root is not null)
                    {
                        enclosingRoots[node] = root;
                        if(SyntaxOf(node) is { } syntax)
                        {
                            syntaxRoots[syntax] = root;
                        }
                    }
                }
            }
        }

        public bool Contains(object node)
        {
            return node is FunctionReferenceExpression group ? groups.Contains(group)
                : !enclosingRoots.TryGetValue(node, out var body) || bodies.Contains(body);
        }

        public IEnumerable<TypeSubstitution> At(object node)
        {
            return node is FunctionReferenceExpression group ? groups[group]
                : enclosingRoots.TryGetValue(node, out var body) ? bodies[body] : [TypeSubstitution.Empty];
        }

        public IEnumerable<TypeSubstitution> AtSyntax(SyntaxNode syntax)
        {
            for(var current = syntax; current is not null; current = current.Parent)
            {
                if(syntaxRoots.TryGetValue(current, out var body))
                {
                    return bodies[body];
                }
            }

            return [TypeSubstitution.Empty];
        }
    }

    private static object? NestedRoot(object node)
    {
        return node switch
        {
            LambdaExpression lambda => (object?)lambda.Body ?? lambda.Result,
            LocalFunctionStatement local => local.Body,
            AsyncBlockExpression block => block.Body,
            _ => null,
        };
    }

    private static SyntaxNode? SyntaxOf(object node)
    {
        return node switch
        {
            Expression expression => expression.Node,
            LocalFunctionStatement local => local.Function.DeclarationNode,
            ObjectInitializerAssignment entry => entry.Node,
            Pattern pattern => pattern.Node,
            PropertySubpattern subpattern => subpattern.Node,
            _ => null,
        };
    }
}