using Mist.ProgramAnalysis.Content;
using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis;

internal static partial class CloneDispatch
{
    public static ImmutableDictionary<ConcreteType, Evidence> OfBodies(FlowGraphs flowGraphs,
        IEnumerable<SourceRoot> bodies, Func<SourceRoot, IEnumerable<(object Node, Scope? Scope)>> nodesOf, IEnumerable<MemberClosing> members,
        IEnumerable<ConcreteType> candidates)
    {
        var nodes = new List<(object Node, Scope? Scope)>();
        var accessors = new Dictionary<object, PropertyAccessor>(ReferenceEqualityComparer.Instance);
        var initializedTypes = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        var backingAccessors = new HashSet<PropertyAccessor>(ReferenceEqualityComparer.Instance);
        var functionBodies = new Dictionary<FunctionReferenceExpression, SourceRoot>(ReferenceEqualityComparer.Instance);
        var nestedBodies = new HashSet<SourceRoot>();
        var callableUses = new List<(Expression Site, SourceRoot Body)>();
        var getterRoots = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var initialization = new StaticInitializationUses();
        foreach(var body in bodies)
        {
            var (getter, setter, memberScope) = body.Member switch
            {
                Property property => (property.Getter, property.Setter, property.Scope),
                Indexer indexer => (indexer.Getter, indexer.Setter, indexer.Scope),
                _ => (null, null, null),
            };
            var accessor = PurityInference.AccessorOf(getter, setter, body.Root);
            if(ReferenceEquals(body.Root, CallableGetter.RootOf(getter)) && CallableGetter.Of(body.Member) is { Fixed: true })
            {
                _ = getterRoots.Add(body.Root);
            }

            var initializerMember = body.Member switch
            {
                Field { Modifiers.IsStatic: true } field => field.Scope,
                Property { Modifiers.IsStatic: true } property when ReferenceEquals(body.Root, property.Initializer) => property.Scope,
                Constructor { Modifiers.IsStatic: true } constructor => constructor.Scope,
                _ => null,
            };
            var initializerType = initializerMember is not null ? body.Owner as ConcreteType : null;
            if(initializerType is not null)
            {
                _ = initializedTypes.Add(initializerType);
            }

            initialization.Register(body, initializerType);
            foreach(var (node, scope) in nodesOf(body))
            {
                initialization.Record(node, body);
                var enclosing = initializerType is not null && ReferenceEquals(scope, initializerMember)
                    ? initializerType.StaticInitializers
                    : scope;
                nodes.Add((node, enclosing));
                if(node is FunctionReferenceExpression function)
                {
                    _ = functionBodies.TryAdd(function, body);
                }

                if(NestedRoot(node) is not null)
                {
                    _ = nestedBodies.Add(body);
                }

                if(node is Expression expression && (expression is InvocationExpression or FunctionReferenceExpression
                    || CallableGetter.Of(expression) is not null))
                {
                    callableUses.Add((expression, body));
                }

                if(accessor is not null && ReferenceEquals(scope, memberScope))
                {
                    accessors[node] = accessor;
                    if(node is BackingFieldReferenceExpression { Property.Modifiers.IsStatic: true })
                    {
                        _ = backingAccessors.Add(accessor);
                    }
                }
            }
        }

        if(!nodes.Any(entry => Receiver(entry.Node) is not null))
        {
            return ImmutableDictionary<ConcreteType, Evidence>.Empty;
        }

        var closings = members.ToList();
        var storage = StaticStorageScopes(initializedTypes, backingAccessors);
        var possible = dispatch(includeEscapes: true, out var hasEscapes);
        if(!hasEscapes || possible.Count == 0)
        {
            return possible;
        }

        // Requiring an invocation at each escape distinguishes established paths even through recursive effects and initializer chains.
        var established = dispatch(includeEscapes: false, out _);
        return possible.SetItems(possible.Where(pair => !established.TryGetValue(pair.Key, out var proof) || proof.UnresolvedArgument is not null)
            .Select(pair => KeyValuePair.Create(pair.Key, pair.Value with { Escaped = true })));

        ImmutableDictionary<ConcreteType, Evidence> dispatch(bool includeEscapes, out bool hasEscapes)
        {
            var dormant = initialization.Dormant();
            while(true)
            {
                var active = nodes.Where(entry => initialization.Active(entry.Node, dormant)).ToList();
                var sites = closings.Where(site => initialization.Active(site, dormant)).ToList();
                var reached = PruneCallableSites(flowGraphs, active, sites, functionBodies, nestedBodies, callableUses, getterRoots,
                    root => initialization.Active(root, dormant), includeEscapes);
                if(!initialization.Activate(active, dormant))
                {
                    hasEscapes = reached?.SawEscape == true;
                    return Of(flowGraphs.Clones, active, sites, accessors, storage, candidates, reached);
                }
            }
        }
    }

    public static ImmutableDictionary<ConcreteType, Evidence> Of(CloneDerivation clones, IReadOnlyList<(object Node, Scope? Scope)> nodes, IEnumerable<MemberClosing> members,
        IReadOnlyDictionary<object, PropertyAccessor>? accessors = null,
        IReadOnlyDictionary<object, InitializerScope>? staticStorage = null,
        IEnumerable<ConcreteType>? candidates = null)
    {
        return Of(clones, nodes, members, accessors, staticStorage, candidates, callableReachability: null);
    }

    private static ImmutableDictionary<ConcreteType, Evidence> Of(CloneDerivation clones, IReadOnlyList<(object Node, Scope? Scope)> nodes, IEnumerable<MemberClosing> members,
        IReadOnlyDictionary<object, PropertyAccessor>? accessors, IReadOnlyDictionary<object, InitializerScope>? staticStorage,
        IEnumerable<ConcreteType>? candidates, CallableReachability? callableReachability)
    {
        var pending = new Queue<(IMistType Type, object? In)>();
        var calls = new List<AbstractCall>();
        var values = new HashSet<(IMistType Type, object? In)>();
        var closings = members.ToList();
        var directions = new Dictionary<Expression, AccessDirection>(ReferenceEqualityComparer.Instance);
        var accesses = new Dictionary<(Scope, SyntaxNode), AccessorUse>();
        var accessorSites = new Dictionary<SyntaxNode, PropertyAccessor>(ReferenceEqualityComparer.Instance);
        var initializerTargets = new Dictionary<(Scope, SyntaxNode), InitializerScope>();
        var initializerSites = new List<ClosingSite>();
        var reached = ImmutableDictionary.CreateBuilder<ConcreteType, Evidence>(ReferenceEqualityComparer.Instance);

        foreach(var (node, scope) in nodes)
        {
            var accessor = accessors?.GetValueOrDefault(node);
            var within = (object?)accessor ?? DeclarationScope(scope);
            if(accessor is not null)
            {
                var site = node switch
                {
                    Expression expressionSite => expressionSite.Node,
                    ObjectInitializerAssignment { IsTargetFailed: false } entry when entry.Add is not null || entry.Member is PropertyResult => entry.Node,
                    _ => null,
                };
                if(site is not null)
                {
                    accessorSites[site] = accessor;
                }
            }

            if(Receiver(node) is { } receiver)
            {
                foreach(var closing in callableReachability?.At(node) ?? [TypeSubstitution.Empty])
                {
                    var argument = closing.Apply(ValueType(receiver), interner: null);
                    if(argument is UnknownType && ValueType(receiver) is TypeParameter parameter)
                    {
                        RetainCompatible(parameter, parameter, candidates, reached);
                    }
                    else
                    {
                        pending.Enqueue((argument, within));
                    }
                }
            }

            if(node is Expression triggering)
            {
                RecordInitialization(triggering, scope, within, initializerTargets, initializerSites);
            }

            if(node is FunctionReferenceExpression group
                && TypeInitializer.StaticCall(group.Method, group.Receiver) is { Member: { } member } trigger
                && Initializes(trigger, scope) is { } initializer)
            {
                initializerTargets[(member, group.Node)] = initializer.StaticInitializers;
            }

            switch(node)
            {
                case AssignmentExpression assignment:
                    foreach(var (target, _) in Deconstructions.Pairs(assignment))
                    {
                        directions[target] = StorageLocations.ReturnedReference(target) is null ? AnalysisContext.AssignmentDirection(assignment) : AccessDirection.Read;
                    }

                    break;
                case CompoundAssignmentExpression compound:
                    directions[compound.Target] = StorageLocations.ReturnedReference(compound.Target) is null ? AccessDirection.ReadWrite : AccessDirection.Read;
                    break;
                case SwapExpression or ReplaceExpression:
                    foreach(var target in Exchanges.Written(node))
                    {
                        directions[target] = AccessDirection.ReadWrite;
                    }

                    break;
                case InvocationExpression { Method: { } method } call when CallReceiver(call) is { } type:
                    AddAbstractCall(method, type, call.Node, within, calls);
                    break;
                case FunctionReferenceExpression { Receiver: { } receiverValue, Method: { } method } reference:
                    foreach(var closing in callableReachability?.At(reference) ?? [TypeSubstitution.Empty])
                    {
                        var receiverType = closing.Apply(receiverValue.Type, interner: null);
                        AddAbstractCall(method, receiverType is UnknownType ? receiverValue.Type : receiverType, reference.Node, within, calls);
                    }

                    break;
                case MemberAccessExpression { Member: PropertyResult { Property: var property } } access:
                    var direction = directions.GetValueOrDefault(access, AccessDirection.Read);
                    RecordAccess(property.Scope, access.Node, property.Getter, property.Setter, direction, accesses);
                    AddAbstractCall(property, BoundReceiver(access), access.Node, within, calls, direction);
                    break;
                case PropertyReferenceExpression reference:
                    RecordAccess(reference.Property.Scope, reference.Node, reference.Property.Getter, reference.Property.Setter,
                        directions.GetValueOrDefault(reference, AccessDirection.Read), accesses);
                    break;
                case ExtensionPropertyAccessExpression extension:
                    RecordAccess(extension.Property.Scope, extension.Node, extension.Property.Getter, extension.Property.Setter,
                        directions.GetValueOrDefault(extension, AccessDirection.Read), accesses);
                    break;
                case ObjectInitializerAssignment { IsTargetFailed: false, Member: PropertyResult { Property: var initialized } } entry:
                    RecordAccess(initialized.Scope, entry.Node, null, initialized.Setter, AccessDirection.Write, accesses);
                    break;
                case IndexExpression { Indexer: { } indexer } index:
                    var indexing = directions.GetValueOrDefault(index, AccessDirection.Read);
                    RecordAccess(indexer.Scope, index.Node, indexer.Getter, indexer.Setter, indexing, accesses);
                    AddAbstractCall(indexer, index.Receiver.Type, index.Node, within, calls, indexing);
                    break;
                case PropertyPattern pattern:
                    foreach(var subpattern in pattern.Subpatterns)
                    {
                        if(PatternCalls.GetterOf(subpattern) is not { } tested)
                        {
                            continue;
                        }

                        if(accessor is not null)
                        {
                            accessorSites[subpattern.Node] = accessor;
                        }

                        RecordAccess(tested.Scope, subpattern.Node, tested.Getter, null, AccessDirection.Read, accesses);
                        AddAbstractCall(tested, pattern.NarrowedType, subpattern.Node, within, calls);
                    }

                    break;
                case NewExpression allocation:
                    BindConstruction(allocation, scope, closings);
                    break;
            }

            if(node is Expression expression && IsConcreteValue(expression))
            {
                _ = values.Add((ValueType(expression.Type), within));
            }
        }

        if(pending.Count == 0)
        {
            return reached.ToImmutable();
        }

        var sites = closings.SelectMany(closing => RecordedSites(closing, accesses, accessorSites, staticStorage, initializerTargets))
            .Concat(initializerSites).Concat(AbstractClosings(clones, calls, values, closings)).ToList();
        var incoming = sites.ToLookup(site => site.Target, ReferenceEqualityComparer.Instance);
        var byTarget = sites.Where(site => MayDispatch(site, incoming, []))
            .ToLookup(site => site.Target, ReferenceEqualityComparer.Instance);
        var visited = new HashSet<(TypeParameter Parameter, object Context)>();

        while(pending.TryDequeue(out var receiver))
        {
            var type = ValueType(receiver.Type);
            switch(type)
            {
                case TypeParameter parameter when receiver.In is { } within && visited.Add((parameter, within)):
                    foreach(var closing in byTarget[within])
                    {
                        if(closing.Substitution.Bindings.TryGetValue(parameter, out var argument))
                        {
                            var origin = closing.Within;
                            if(argument is TypeParameter open && (origin is null || !byTarget[origin].Any(site => site.Substitution.Bindings.ContainsKey(open))))
                            {
                                var declaration = DeclarationScope(open.Scope);
                                if(declaration is not null && byTarget[declaration].Any(site => site.Substitution.Bindings.ContainsKey(open)))
                                {
                                    origin = declaration;
                                }
                                else if(origin is null || byTarget.Contains(origin) || !LexicallyAvailable(open, origin))
                                {
                                    RetainCompatible(open, parameter, candidates, reached);
                                }
                            }

                            if(argument is UnknownType)
                            {
                                RetainCompatible(parameter, parameter, candidates, reached);
                            }
                            else
                            {
                                pending.Enqueue((argument, origin));
                            }
                        }
                    }

                    break;
                case ConstructedType { TypeArguments: [var self] } closing
                    when closing.Definition.FullyQualifiedName == WellKnownTypes.IClonable.FullyQualifiedName:
                    pending.Enqueue((self, receiver.In));
                    break;
                default:
                    if(Concrete(type) is { DerivedCloneConformance: not null } concrete)
                    {
                        reached[concrete] = new Evidence(type, UnresolvedArgument: null);
                    }

                    break;
            }
        }

        return reached.ToImmutable();
    }

    private static void RecordAccess(Scope? target, SyntaxNode node, PropertyAccessor? getter, PropertyAccessor? setter,
        AccessDirection direction, Dictionary<(Scope, SyntaxNode), AccessorUse> accesses)
    {
        if(target is not null)
        {
            accesses[(target, node)] = new AccessorUse(getter, setter, direction);
        }
    }

    private static IEnumerable<ClosingSite> RecordedSites(MemberClosing closing,
        Dictionary<(Scope, SyntaxNode), AccessorUse> accesses,
        Dictionary<SyntaxNode, PropertyAccessor> accessorSites,
        IReadOnlyDictionary<object, InitializerScope>? staticStorage,
        Dictionary<(Scope, SyntaxNode), InitializerScope> initializerTargets)
    {
        var within = (object?)accessorSites.GetValueOrDefault(closing.Node) ?? DeclarationScope(closing.BoundIn);
        var initialized = initializerTargets.GetValueOrDefault((closing.Target, closing.Node));
        if(initialized is not null)
        {
            yield return new ClosingSite(initialized, closing.Substitution, within);
        }

        IEnumerable<object> targets = accesses.TryGetValue((closing.Target, closing.Node), out var access)
            ? access.Selected()
            : [closing.Target];
        foreach(var target in targets)
        {
            yield return new ClosingSite(target, closing.Substitution, within);
            // Access to static storage can run all initializers of the same closed type.
            if(staticStorage?.GetValueOrDefault(target) is { } initializer && !ReferenceEquals(initializer, initialized))
            {
                yield return new ClosingSite(initializer, closing.Substitution, within);
            }
        }
    }

    private static void RecordInitialization(Expression expression, Scope? scope, object? within,
        Dictionary<(Scope, SyntaxNode), InitializerScope> targets, List<ClosingSite> sites)
    {
        foreach(var trigger in TypeInitializer.TriggeredBy(expression))
        {
            if(Initializes(trigger, scope) is not { } type)
            {
                continue;
            }

            if(trigger.Member is { } member)
            {
                targets[(member, expression.Node)] = type.StaticInitializers;
            }
            else if(trigger.Precise && trigger.Named is { } constructed)
            {
                foreach(var (declaring, _, substitution) in ConformanceAnalyzer.ReceiverChain(constructed))
                {
                    if(ReferenceEquals(declaring, type) && substitution.Bindings.Count > 0)
                    {
                        sites.Add(new ClosingSite(type.StaticInitializers, substitution, within));
                    }
                }
            }
        }
    }

    private static ConcreteType? Initializes(Trigger trigger, Scope? scope)
    {
        return trigger.Type is ConcreteType type && new TypeInitializer(type) is { IsPrecise: true } initializer
            && !initializer.NotRunBy(trigger, EnclosingType(scope)) ? type : null;
    }

    private static MistType? EnclosingType(Scope? scope)
    {
        for(var current = scope; current is not null; current = current.Parent)
        {
            if(current is TypeScope type)
            {
                return type.Type;
            }
        }

        return null;
    }

    private static IEnumerable<ClosingSite> AbstractClosings(CloneDerivation clones,
        List<AbstractCall> calls,
        HashSet<(IMistType Type, object? In)> values,
        List<MemberClosing> closings)
    {
        if(calls.Count == 0)
        {
            yield break;
        }

        var byUse = closings.ToLookup(closing => (closing.Target, closing.Node));
        var candidates = values.SelectMany(value => QualifiedAnswers.Reached(value.Type)
            .Select(reached => (value.Type, value.In, reached.Closing, reached.Abstract, reached.Substitution, reached.Conformance)))
            .ToLookup(candidate => candidate.Abstract);
        foreach(var call in calls)
        {
            foreach(var candidate in candidates[call.Owner].Where(candidate => MayMatch(call.Closing, candidate.Closing)))
            {
                var dispatch = new Dispatch(call, candidate.Type, candidate.Closing);
                var fillers = ConformanceAnalyzer.Fillers(candidate.Type).ToList();
                if(call.Slot is Property property)
                {
                    var answer = ConformanceAnswers.Property(clones, property, candidate.Substitution, fillers, candidate.Conformance,
                        interner: null, closing: candidate.Closing, receiver: candidate.Type);
                    if(answer is not null)
                    {
                        var access = new AccessorUse(answer.Member.Getter, answer.Member.Setter, call.Direction);
                        foreach(var accessor in access.Selected())
                        {
                            yield return new ClosingSite(accessor, answer.Source, candidate.In, dispatch);
                        }
                    }

                    continue;
                }

                if(call.Slot is Indexer indexer)
                {
                    if(ConformanceAnswers.Indexer(indexer, candidate.Substitution, fillers, interner: null) is { } answer)
                    {
                        var source = ConformanceAnswers.SourceClosing(answer, fillers);
                        var access = new AccessorUse(answer.Getter, answer.Setter, call.Direction);
                        foreach(var accessor in access.Selected())
                        {
                            yield return new ClosingSite(accessor, source, candidate.In, dispatch, Indexer: answer);
                        }
                    }

                    continue;
                }

                var slot = (Method)call.Slot;
                var method = ConformanceAnswers.Method(clones, slot, candidate.Substitution, fillers, candidate.Conformance,
                    interner: null, receiver: candidate.Type, closing: candidate.Closing)?.Member;
                if(method?.Scope is { } methodScope)
                {
                    var source = ConformanceAnswers.SourceClosing(method, fillers, candidate.Type);
                    yield return new ClosingSite(methodScope, source, candidate.In, dispatch, method);

                    foreach(var use in byUse[(slot.Scope, call.Node)])
                    {
                        var arguments = slot.TypeParametersList.Select(parameter => use.Substitution.Apply(parameter, interner: null)).ToArray();
                        var closing = TypeSubstitution.ForParameters(method.TypeParametersList, arguments);
                        if(closing.Bindings.Count > 0)
                        {
                            yield return new ClosingSite(methodScope, closing, call.Within, dispatch);
                        }
                    }
                }
            }
        }
    }

    private static bool MayDispatch(ClosingSite site, ILookup<object, ClosingSite> incoming, HashSet<object> visited)
    {
        return site.Dispatch is not { } dispatch
            || MayMatchAt(dispatch.Call.Receiver, dispatch.Call.Within, dispatch, incoming, visited);
    }

    private static bool MayMatchAt(IMistType receiver, object? within, Dispatch dispatch,
        ILookup<object, ClosingSite> incoming, HashSet<object> visited)
    {
        if(!MayReceive(receiver, dispatch))
        {
            return false;
        }

        if(!ContextKeys.IsOpen(receiver) || within is null || !incoming.Contains(within) || !visited.Add(within))
        {
            return true;
        }

        var parameters = CastAnalyzer.TypeParameters(receiver).ToHashSet();
        var sites = incoming[within].Where(site => site.Substitution.Bindings.Keys.Any(parameters.Contains)).ToList();
        // Resolve incoming dispatches before using their substitutions, with a conservative match on recursive scope paths.
        var matches = sites.Count == 0 || sites.Any(site => MayDispatch(site, incoming, visited)
            && MayMatchAt(site.Substitution.Apply(receiver, interner: null), site.Within, dispatch, incoming, visited));
        _ = visited.Remove(within);
        return matches;
    }

    private static bool MayReceive(IMistType receiver, Dispatch dispatch)
    {
        receiver = ValueType(receiver);
        if(receiver is TypeParameter || MayMatch(receiver, dispatch.Closing))
        {
            return true;
        }

        if(Concrete(receiver) is not null)
        {
            return ConformanceAnalyzer.ReceiverChain(dispatch.Concrete).Any(entry => MayMatch(receiver, entry.Reached));
        }

        return ConformanceAnalyzer.ReachedTypes([receiver], interner: null, conformer: null)
            .Any(entry => MayMatch(entry.Type, dispatch.Closing));
    }

    private static bool MayMatch(IMistType receiver, IMistType candidate)
    {
        receiver = ValueType(receiver);
        candidate = ValueType(candidate);

        return ReferenceEquals(receiver, candidate) || receiver is TypeParameter or UnknownType || candidate is TypeParameter or UnknownType
            || (receiver is ConstructedType left && candidate is ConstructedType right
                && ReferenceEquals(left.Definition, right.Definition)
                && left.TypeArguments.Count == right.TypeArguments.Count
                && left.TypeArguments.Zip(right.TypeArguments).All(pair => MayMatch(pair.First, pair.Second))
                && (left.Enclosing is null ? right.Enclosing is null : right.Enclosing is not null && MayMatch(left.Enclosing, right.Enclosing)))
            || ContextKeys.Same(receiver, candidate);
    }

    private static void AddAbstractCall(object member, IMistType receiver, SyntaxNode node, object? within,
        List<AbstractCall> calls, AccessDirection direction = AccessDirection.Read)
    {
        var slot = member is Method { SourceDeclaration: { } source } ? source : member;
        var owner = slot is Indexer indexer ? indexer.DeclaringType as AbstractType : QualifiedAnswers.SlotOwner(slot);
        if(owner is null || (slot is Method method && CloneCalls.IsSlot(method)))
        {
            return;
        }

        var type = ValueType(receiver);
        var roots = type is TypeParameter parameter
            ? parameter.ConstraintsList.OfType<TypeConstraint>().Select(bound => bound.ConstraintType)
            : [type];
        foreach(var (closing, definition, _) in ConformanceAnalyzer.ReachedTypes(roots, interner: null, conformer: null))
        {
            if(ReferenceEquals(definition, owner))
            {
                calls.Add(new AbstractCall(slot, owner, type is TypeParameter ? type : closing, closing, node, within, direction));
            }
        }
    }

    private static void BindConstruction(NewExpression allocation, Scope? scope, List<MemberClosing> closings)
    {
        var constructor = allocation.Constructor;
        foreach(var (owner, _, closing) in ConformanceAnalyzer.ReceiverChain(ValueType(allocation.Type)))
        {
            var visited = new HashSet<Constructor>();
            while(constructor is not null && ReferenceEquals(constructor.DeclaringType, owner) && visited.Add(constructor))
            {
                if(constructor.Scope is { } target)
                {
                    closings.Add(new MemberClosing(target, closing, allocation.Node, scope));
                }

                constructor = constructor.ChainKind switch
                {
                    ConstructorChainKind.This or ConstructorChainKind.Base => constructor.ChainedConstructor,
                    _ => ImplicitConstructorSelection.Of(owner) as Constructor,
                };
            }

            constructor ??= ImplicitConstructorSelection.Of(owner) as Constructor;
        }
    }

    private static Scope? DeclarationScope(Scope? scope)
    {
        while(scope is not null and not (MemberScope or TypeScope))
        {
            if(scope is InitializerScope { Parent: TypeScope { Type: ConcreteType type } }
                && ReferenceEquals(scope, type.StaticInitializers))
            {
                return scope;
            }

            scope = scope.Parent;
        }

        if(scope is MethodScope { Parent: TypeScope { Type: ConcreteType owner } }
            && owner.ConstructorsList.Exists(constructor => constructor.Modifiers.IsStatic && ReferenceEquals(constructor.Scope, scope)))
        {
            return owner.StaticInitializers;
        }

        return scope;
    }

    private static IMistType ValueType(IMistType type)
    {
        return OwnedTypes.Unwrapped(OptionalUnion.InnerType(type) ?? type);
    }

    private static bool IsConcreteValue(Expression expression)
    {
        return expression is not (TypeReferenceExpression or MethodReferenceExpression or MethodGroupExpression)
            && Concrete(ValueType(expression.Type)) is not null;
    }

    private static ConcreteType? Concrete(IMistType type)
    {
        return (type as ConstructedType)?.Definition as ConcreteType ?? type as ConcreteType;
    }

    private static IMistType? CallReceiver(InvocationExpression call)
    {
        return call.Receiver is MemberAccessExpression access ? BoundReceiver(access) : Operands.ReceiverOf(call)?.Type;
    }

    private static IMistType BoundReceiver(MemberAccessExpression access)
    {
        var receiver = access.Receiver.Type;
        return ValueType(receiver) is TypeParameter ? receiver : access.BoundReceiverType ?? receiver;
    }

    private static IMistType? Receiver(object node)
    {
        return node switch
        {
            InvocationExpression { Method: { } method } call when CloneCalls.IsSlot(method) => CallReceiver(call),
            FunctionReferenceExpression { Method: { } method } reference when CloneCalls.IsSlot(method) => reference.Receiver?.Type,
            CloneExpression { CopiesOwnedFields: false } clone when ValueType(clone.Type) is TypeParameter parameter
                && CloneDerivation.ClonableBound(parameter) is not null => parameter,
            _ => null,
        };
    }

    private sealed record AccessorUse(PropertyAccessor? Getter, PropertyAccessor? Setter, AccessDirection Direction)
    {
        public IEnumerable<PropertyAccessor> Selected()
        {
            if(Direction.HasFlag(AccessDirection.Read) && Getter is not null)
            {
                yield return Getter;
            }

            if(Direction.HasFlag(AccessDirection.Write) && Setter is not null)
            {
                yield return Setter;
            }
        }
    }

    private sealed record AbstractCall(object Slot, AbstractType Owner, IMistType Receiver, IMistType Closing, SyntaxNode Node, object? Within, AccessDirection Direction);

    private sealed record Dispatch(AbstractCall Call, IMistType Concrete, IMistType Closing);

    private sealed record ClosingSite(object Target, TypeSubstitution Substitution, object? Within, Dispatch? Dispatch = null, Method? Method = null, Indexer? Indexer = null);
}