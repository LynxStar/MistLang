using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Sources = System.Collections.Immutable.ImmutableHashSet<Mist.ProgramAnalysis.FunctionValueUses.Callable>;

namespace Mist.ProgramAnalysis;

internal sealed partial class FunctionValueUses(FlowGraphs flowGraphs,
    Func<Expression, Method, TypeSubstitution, IEnumerable<FunctionValueUses.Target>> targetsOf,
    Func<Expression, TypeSubstitution, IEnumerable<FunctionValueUses.GetterTarget>> gettersOf, bool includeEscapes) : IFlowLattice<FunctionValueUses.State?>
{
    private static readonly Sources Unknown = [new Callable(null, null, TypeSubstitution.Empty)];

    private readonly Dictionary<Expression, Body> closures = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Method, Body> localFunctions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Body> roots = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Method> bodiesWithCallableUses = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<(FunctionReferenceExpression Group, TypeSubstitution Closing)> invoked = [];
    private readonly HashSet<(FunctionReferenceExpression Group, TypeSubstitution Closing)> escaped = [];
    private readonly HashSet<(object Root, TypeSubstitution Closing)> reachedBodies = [];
    private bool sawEscape;

    private bool TrackOrigins { get; init; }

    internal sealed class LocalSources(FlowGraphs graphs, object root)
    {
        private readonly Lazy<Dictionary<Expression, Sources>> reads = new(() => ReadSources(graphs, root));

        public IEnumerable<Expression>? Of(Expression read)
        {
            var origins = reads.Value.GetValueOrDefault(read);
            return origins is { Count: > 0 } ? origins.Select(origin => origin.Expression ?? read) : null;
        }
    }

    private static Dictionary<Expression, Sources> ReadSources(FlowGraphs graphs, object root)
    {
        var uses = new FunctionValueUses(graphs, (_, _, _) => [], (_, _) => [], includeEscapes: false) { TrackOrigins = true };
        var reads = new Dictionary<Expression, Sources>(ReferenceEqualityComparer.Instance);
        uses.Solve(uses.RegisterRoot(root, null), false, (state, step) =>
        {
            if(step is { Kind: FlowStepKind.Evaluate, Node: Expression read } && Locations(state, read) is { } slots)
            {
                reads[read] = reads.GetValueOrDefault(read, []).Union(ReadLocations(state, slots));
            }
        });
        return reads;
    }

    public static Reachability FindReachability(FlowGraphs flowGraphs, IEnumerable<SourceRoot> roots, ILookup<object, SourceRoot> callers,
        Func<Expression, Method, TypeSubstitution, IEnumerable<Target>> targetsOf,
        Func<Expression, TypeSubstitution, IEnumerable<GetterTarget>> gettersOf, IReadOnlySet<object> trackedGetters, bool includeEscapes)
    {
        var uses = new FunctionValueUses(flowGraphs, targetsOf, gettersOf, includeEscapes);
        var pendingRoots = new Queue<SourceRoot>(roots);
        var seen = new HashSet<SourceRoot>();
        while(pendingRoots.TryDequeue(out var root))
        {
            if(!seen.Add(root))
            {
                continue;
            }

            if(root.Member is Method method && FollowCallers(method))
            {
                _ = uses.bodiesWithCallableUses.Add(method);
            }

            foreach(var caller in callers[root.Root])
            {
                pendingRoots.Enqueue(caller);
            }
        }

        foreach(var root in seen)
        {
            var method = root.Member as Method;
            // Independent entries check body effects. Only unmodeled callers observe their outputs.
            var outputsEscape = method is not null ? !KnownCallers(root, method)
                : root.Assembly is { Kind: MistAssemblyKind.Self, IsLibrary: true } || !trackedGetters.Contains(root.Root);
            uses.Solve(uses.RegisterRoot(root.Root, method, root.Member as Indexer), outputsEscape);
        }

        return new Reachability(uses.invoked, uses.escaped, uses.sawEscape,
            uses.reachedBodies.ToLookup(entry => entry.Root, entry => entry.Closing, ReferenceEqualityComparer.Instance));
    }

    public static bool FollowCallers(Method method)
    {
        return IsPrivateBody(method) || (method is { Body: not null, Modifiers.IsAsync: false } and not Constructor
            && HasFixedTarget(method));
    }

    internal static bool KnownCallers(SourceRoot root, Method method)
    {
        return root.Assembly is { Kind: MistAssemblyKind.Self, IsLibrary: true } ? IsPrivateBody(method) : FollowCallers(method);
    }

    private static bool IsPrivateBody(Method method)
    {
        return method is
        {
            Body: not null,
            Modifiers: { Accessibility: Accessibility.Private, IsAsync: false },
            IsTopLevelProgram: false,
            ImplementedClosing: null,
        } && method is not Constructor && method.DeclaringType?.Assembly?.EntryPoints.Contains(method) != true;
    }

    private Body RegisterRoot(object root, Method? method, Indexer? indexer = null)
    {
        if(!roots.TryGetValue(root, out var body))
        {
            var graph = flowGraphs.GraphOf(root);
            body = new(root, graph, ParametersOf(root, method?.ParametersList ?? indexer?.ParametersList), parent: null);
            roots.Add(root, body);
            RegisterNested(body);
        }

        return body;
    }

    private static IReadOnlyList<LocalVariable?> ParametersOf(object root, IReadOnlyList<Parameter>? parameters)
    {
        if(parameters is null || parameters.Count == 0)
        {
            return [];
        }

        var locals = BodyWalker.DescendantsAndSelf(root).OfType<LocalReferenceExpression>()
            .Select(reference => reference.Local).Where(variable => variable.Parameter is not null)
            .ToLookup(variable => variable.Parameter);
        return parameters.Select(parameter => locals[parameter].FirstOrDefault()).ToArray();
    }

    private void RegisterNested(Body enclosing)
    {
        foreach(var (introducer, graph) in enclosing.Graph.Nested)
        {
            var body = introducer switch
            {
                LambdaExpression lambda => closures[lambda] = new((object?)lambda.Body ?? lambda.Result!, graph, lambda.Parameters, enclosing),
                AsyncBlockExpression block => closures[block] = new(block.Body, graph, [], enclosing),
                LocalFunctionStatement function => localFunctions[function.Function] = new(function.Body, graph, function.Parameters, enclosing),
                _ => throw new InvalidOperationException($"Unexpected nested flow body '{introducer.GetType().Name}'."),
            };
            RegisterNested(body);
        }
    }

    public State? Transfer(State? state, FlowStep step)
    {
        return state is null ? null : StepInBody(state, step, report: false);
    }

    private State? Step(State state, FlowStep step, bool report)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement declaration }:
                return declaration.Local.IsRef
                    ? BindAlias(state, declaration.Local, declaration.Initializer)
                    : AfterWrite(Store(state, declaration.Local, ValueOf(state, declaration.Initializer)), report);
            case { Kind: FlowStepKind.Introduce, Node: TupleDeconstructionStatement split, Variable: { } variable }:
                var index = split.Targets.Index().First(pair => ReferenceEquals(pair.Item, variable)).Index;
                return AfterWrite(Store(state, variable, Select(ValueOf(state, split.Initializer), index)), report);
            case { Kind: FlowStepKind.Bind, Variable: { } binding }:
                var bound = ValueOf(state, step.BindingSource);
                foreach(var position in step.BindingElements ?? [])
                {
                    bound = Select(bound, position);
                }

                return AfterWrite(Store(state, binding, bound), report);
            case { Kind: FlowStepKind.Evaluate, Node: RefRebindStatement } when SourceBinding.Of(step.Node) is { Local: var local } rebind:
                return BindAlias(state, local, rebind.Source);
            case { Kind: FlowStepKind.Run, Node: AssignmentExpression coalescing }:
                return Remember(state, coalescing, ValueOf(state, SourceWrite.Of(coalescing).Target));
            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment }:
                var write = SourceWrite.Of(assignment);
                var assigned = ValueOf(state, write.Value);
                state = Remember(state, assignment, assigned);
                return AfterWrite(Assign(state, write.Target, assigned, report), report);
            case { Kind: FlowStepKind.Evaluate, Node: TupleLiteralExpression tuple }:
                var elements = tuple.Elements.SelectMany((element, position) => Embed(ValueOf(state, element), position));
                return Remember(state, tuple, elements.ToImmutableHashSet());
            case { Kind: FlowStepKind.Evaluate, Node: MemberAccessExpression access } when Position(access) is { } position:
                return Remember(state, access, Select(ValueOf(state, access.Receiver), position));
            case { Kind: FlowStepKind.Evaluate, Node: LocalReferenceExpression read }:
                var origins = ReadLocal(state, read.Local);
                return Remember(state, read, TrackOrigins && origins.SetEquals(Unknown) && read.Type is IFunctionType
                    ? [Capture(read, state)] : origins);
            case { Kind: FlowStepKind.Evaluate, Node: SwapExpression or ReplaceExpression }:
                return Exchange(state, (Expression)step.Node, report);
            case { Kind: FlowStepKind.Evaluate, Node: FunctionReferenceExpression or LambdaExpression }:
                var function = (Expression)step.Node;
                return Remember(state, function, [Capture(function, state)]);
            case { Kind: FlowStepKind.Evaluate, Node: AsyncBlockExpression block }:
                return ReplayWrites(state, Join(state, Invoke(Capture(block, state), state, report, call: null))!, report);
            case { Kind: FlowStepKind.Evaluate, Node: InvocationExpression call }:
                state = Remember(state, call, TrackOrigins && call.Type is IFunctionType ? [Capture(call, state)] : Unknown);
                return call.Method is { } method
                    ? InvokeMethod(call, method, state.Frame.Closing, null, state, report, call)
                    : InvokeDelegate(call, state, report);
            case { Kind: FlowStepKind.Evaluate, Node: Expression read }
                when CallableGetter.Of(read) is not null:
                return ReadGetter(read, state, report);
            case { Kind: FlowStepKind.Evaluate, Node: ReturnStatement returned }:
                return Return(state, returned.Value, report);
            case { Kind: FlowStepKind.Evaluate or FlowStepKind.Run } when step.Node is not
                (CoalesceExpression or SwitchArm or RefRebindStatement or SwitchExpression or IsPatternExpression
                or ExpressionStatement or LocalFunctionStatement or TupleElement
                or ImplicitConversionExpression { Operator: null } or CastExpression { Operator: null } or AsExpression):
                var operands = BodyWalker.ChildrenOf(step.Node).OfType<Expression>();
                return Escape(operands.SelectMany(operand => ValueOf(state, operand)), state, report);
            default:
                return state;
        }
    }

    private Callable Capture(Expression expression, State state)
    {
        var enclosing = expression is FunctionReferenceExpression reference
            ? localFunctions.GetValueOrDefault(reference.Method)?.Parent : closures.GetValueOrDefault(expression)?.Parent;
        return new(expression, state.Frame.Find(enclosing), state.Frame.Closing);
    }

    private State? InvokeDelegate(InvocationExpression call, State state, bool report)
    {
        State? result = null;
        foreach(var value in ValueOf(state, call.Receiver))
        {
            if(report && value.Expression is FunctionReferenceExpression reference)
            {
                _ = invoked.Add((reference, value.Closing));
            }

            result = Join(result, Invoke(value, state, report, call));
        }

        return result;
    }

    private State Escape(IEnumerable<Callable> values, State state, bool report)
    {
        var result = state;
        foreach(var source in values)
        {
            if(source.Expression is null)
            {
                continue;
            }

            sawEscape |= report;
            if(!includeEscapes)
            {
                continue;
            }

            var value = source with { Path = null };
            if(report && value.Expression is FunctionReferenceExpression reference)
            {
                _ = escaped.Add((reference, value.Closing));
            }

            if(value.Capture is not null)
            {
                result = result with { Escaped = result.Escaped.Add(value) };
            }

            result = Join(result, Invoke(value, state, report, call: null))!;
        }

        return ReplayWrites(state, result, report);
    }

    private State ReplayWrites(State before, State after, bool report)
    {
        return SameEntries(before.Values, after.Values) ? after : AfterWrite(after, report);
    }

    private State? Invoke(Callable value, State state, bool report, InvocationExpression? call)
    {
        var after = value.Expression switch
        {
            FunctionReferenceExpression function => InvokeMethod(function, function.Method, value.Closing, value.Capture, state, report, call),
            { } expression when closures.TryGetValue(expression, out var body) => Run(body, value.Capture, value.Closing, state, report, call),
            _ => EscapeArguments(state, call, report),
        };
        return value.Expression is LambdaExpression { IsAsync: true } ? Join(state, after) : after;
    }

    private State? ReadGetter(Expression read, State state, bool report)
    {
        State? result = null;
        var hasTarget = false;
        foreach(var getter in gettersOf(read, state.Frame.Closing))
        {
            hasTarget = true;
            var after = Run(RegisterRoot(getter.Root, method: null, getter.Indexer), null, getter.Closing, state, report, call: null, read);
            result = Join(result, after);
        }

        return hasTarget ? result : read is IndexExpression index
            ? Escape(index.Arguments.SelectMany(argument => ValueOf(state, argument)), state, report)
            : state;
    }

    private State? InvokeMethod(Expression site, Method method, TypeSubstitution closing, Activation? capture, State state,
        bool report, InvocationExpression? call)
    {
        State? result = null;
        var hasTarget = false;
        foreach(var target in targetsOf(site, method, closing))
        {
            hasTarget = true;
            var after = CallableBody(target.Method, call, state, target.AbstractDispatch) is { } body
                ? Run(body, capture ?? state.Frame.Find(body.Parent), target.Closing, state, report, call)
                : EscapeArguments(state, call, report);
            result = Join(result, after);
        }

        return hasTarget ? result : EscapeArguments(state, call, report);
    }

    private Body? CallableBody(Method method, InvocationExpression? call, State state, bool abstractDispatch)
    {
        method = method.SourceDeclaration ?? method;
        if(localFunctions.TryGetValue(method, out var local))
        {
            return local;
        }

        if(method is not { Body: { } root, Modifiers.IsAsync: false })
        {
            return null;
        }

        var hasRefParameters = HasRefParameters(method);
        var tracksCallers = bodiesWithCallableUses.Contains(method);
        if(!abstractDispatch && !IsPrivateBody(method) && (!HasFixedTarget(method) || (call is null && !hasRefParameters && !tracksCallers)))
        {
            return null;
        }

        if(call is not null && !tracksCallers
            && !CallableGetter.CanCarry(call.Type) && !hasRefParameters
            && !call.Arguments.Any(argument => !ValueOf(state, argument).SetEquals(Unknown)))
        {
            return null;
        }

        return RegisterRoot(root, method);
    }

    /// <summary>Holds wherever <see cref="CallableBody"/> can answer a body, whatever values the state gives the arguments.</summary>
    private bool MayRun(Method method, InvocationExpression? call, bool abstractDispatch)
    {
        if(method is not { Body: not null, Modifiers.IsAsync: false } || (!abstractDispatch && !IsPrivateBody(method) && !HasFixedTarget(method)))
        {
            return false;
        }

        if(bodiesWithCallableUses.Contains(method) || HasRefParameters(method))
        {
            return true;
        }

        return call is null
            ? abstractDispatch || IsPrivateBody(method) || CallableGetter.CanCarry(method.ReturnType) || method.ParametersList.Any(parameter => MayHold(parameter.Type))
            : CallableGetter.CanCarry(call.Type) || call.Arguments.SelectMany(Operands.Selected).Any(argument => MayHold(argument.Type));
    }

    private static bool MayHold(IMistType type)
    {
        return ((type as ConstructedType)?.Definition ?? type) is not (StructType or EnumType or ClassType { Name: "String", NamespaceName: "Standard" or "System" });
    }

    private static bool HasRefParameters(Method method)
    {
        return method.ParametersList.Any(parameter => parameter.Modifier.IsRef);
    }

    private static bool HasFixedTarget(Method method)
    {
        if(method.Modifiers is { IsStatic: true } or { IsSealed: true } || method.DeclaringBlock is not null
            || method.DeclaringType is StructType or ClassType { IsSealed: true })
        {
            return true;
        }

        // Mist class calls dispatch on the declared type. CLR inheritance and Drop can introduce virtual slots.
        return method.Name != "Drop" && HasMistReceiver(method.DeclaringType);
    }

    internal static bool HasMistReceiver(MemberType? type)
    {
        return type is ClassType owner && ConformanceAnalyzer.ReceiverChain(owner).All(link =>
                !link.Type.BaseUnresolved && link.Type.Assembly.Kind != MistAssemblyKind.Ambient);
    }

    private State EscapeArguments(State state, InvocationExpression? call, bool report)
    {
        return call is null ? state : Escape(call.Arguments.SelectMany(argument => ValueOf(state, argument)), state, report);
    }

    private State Return(State state, Expression? expression, bool report)
    {
        var returned = ValueOf(state, expression);
        var after = current.OutputsEscape ? Escape(returned, state, report) : state;
        return after with { Returned = returned };
    }

    private State AfterWrite(State state, bool report)
    {
        return Escape(state.Escaped, state, report);
    }

    private static State BindAlias(State state, LocalVariable local, Expression? source)
    {
        var targets = Locations(state, source) ?? [local];
        var slot = state.Frame.Location(local);
        if(slot is Storage storage && state.Shared.Contains(storage.Activation))
        {
            targets = targets.Union(state.Aliases.GetValueOrDefault(slot, []));
        }

        return state with { Aliases = state.Aliases.SetItem(slot, targets) };
    }

    private static ImmutableHashSet<object> Targets(State state, LocalVariable local)
    {
        var slot = state.Frame.Location(local);
        return state.Aliases.GetValueOrDefault(slot, [slot]);
    }

    private static bool IsRef(LocalVariable local)
    {
        return local.IsRef || local.Parameter?.Modifier.IsRef == true;
    }

    private static Sources ReadLocal(State state, LocalVariable local)
    {
        return ReadLocations(state, Targets(state, local));
    }

    private static Sources ValueOf(State state, Expression? expression)
    {
        return expression is null ? Unknown : UnionOf(Operands.Selected(expression), value => state.Values.GetValueOrDefault(value, Unknown));
    }

    private static State Remember(State state, object key, Sources values)
    {
        return state with { Values = values.Any(value => value.Expression is not null) ? state.Values.SetItem(key, values) : state.Values.Remove(key) };
    }

    public State? Join(State? left, State? right)
    {
        if(left is null)
        {
            return right;
        }

        if(right is null || ReferenceEquals(left, right))
        {
            return left;
        }

        var values = left.Values;
        foreach(var (key, sources) in right.Values)
        {
            values = Include(values, key, left.Values.GetValueOrDefault(key, Unknown), sources);
        }

        foreach(var (key, sources) in left.Values)
        {
            if(!right.Values.ContainsKey(key))
            {
                values = Include(values, key, sources, Unknown);
            }
        }

        var aliases = left.Aliases;
        foreach(var slot in right.Aliases.Keys.Concat(left.Aliases.Keys))
        {
            aliases = Include(aliases, slot, left.Aliases.GetValueOrDefault(slot, [slot]), right.Aliases.GetValueOrDefault(slot, [slot]));
        }

        return left with
        {
            Values = values,
            Aliases = aliases,
            Shared = left.Shared.Union(right.Shared),
            Escaped = left.Escaped.Union(right.Escaped),
            Returned = left.Returned.Union(right.Returned),
        };
    }

    private static ImmutableDictionary<object, ImmutableHashSet<T>> Include<T>(
        ImmutableDictionary<object, ImmutableHashSet<T>> entries, object key, ImmutableHashSet<T> held, ImmutableHashSet<T> added)
    {
        var union = ReferenceEquals(held, added) ? held : held.Union(added);
        return ReferenceEquals(union, held) && entries.ContainsKey(key) ? entries : entries.SetItem(key, union);
    }

    private static ImmutableHashSet<TItem> UnionOf<T, TItem>(IEnumerable<T> parts, Func<T, ImmutableHashSet<TItem>> itemsOf)
    {
        ImmutableHashSet<TItem>? union = null;
        foreach(var part in parts)
        {
            union = union?.Union(itemsOf(part)) ?? itemsOf(part);
        }

        return union ?? [];
    }

    public bool Same(State? left, State? right)
    {
        return ReferenceEquals(left, right) || (left is not null && right is not null
            && SameEntries(left.Values, right.Values) && SameEntries(left.Aliases, right.Aliases) && left.Escaped.SetEquals(right.Escaped)
            && left.Frame == right.Frame && left.Active.SetEquals(right.Active) && left.Shared.SetEquals(right.Shared)
            && left.Returned.SetEquals(right.Returned));
    }

    private static bool SameEntries<TKey, TValue>(ImmutableDictionary<TKey, ImmutableHashSet<TValue>> left,
        ImmutableDictionary<TKey, ImmutableHashSet<TValue>> right) where TKey : notnull
    {
        return ReferenceEquals(left, right) || (left.Count == right.Count
            && left.All(entry => right.TryGetValue(entry.Key, out var values) && (ReferenceEquals(entry.Value, values) || entry.Value.SetEquals(values))));
    }

    internal sealed record Reachability(
        IReadOnlySet<(FunctionReferenceExpression Group, TypeSubstitution Closing)> Invoked,
        IReadOnlySet<(FunctionReferenceExpression Group, TypeSubstitution Closing)> Escaped,
        bool SawEscape,
        ILookup<object, TypeSubstitution> Bodies);

    internal sealed record Target(Method Method, TypeSubstitution Closing, bool AbstractDispatch = false);

    internal sealed record GetterTarget(object Root, TypeSubstitution Closing, Indexer? Indexer);

    internal sealed class Body(object root, FlowGraph graph, IReadOnlyList<LocalVariable?> parameters, Body? parent)
    {
        public object Root { get; } = root;
        public Body? Parent { get; } = parent;
        public FlowGraph Graph { get; } = graph;
        public IReadOnlyList<LocalVariable?> Parameters { get; } = parameters;
        public IReadOnlySet<LocalVariable> Locals { get; } = graph.Blocks.SelectMany(block => block.Steps)
            .Where(step => step.Kind is FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind)
            .Select(step => step.Variable).Concat(parameters).OfType<LocalVariable>().ToHashSet();
    }

    internal sealed record State(
        ImmutableDictionary<object, Sources> Values,
        ImmutableDictionary<object, ImmutableHashSet<object>> Aliases,
        Activation Frame,
        ImmutableHashSet<Activation> Active,
        ImmutableHashSet<Activation> Shared,
        Sources Escaped,
        Sources Returned)
    {
        public static State EntryFor(Activation frame, bool refOutputsEscape)
        {
            var refParameters = refOutputsEscape ? frame.Body.Parameters.OfType<LocalVariable>().Where(IsRef) : [];
            var aliases = refParameters.ToImmutableDictionary(frame.Location, ImmutableHashSet.Create<object>);
            return new(ImmutableDictionary<object, Sources>.Empty, aliases, frame, [frame], [], [], Unknown);
        }
    }
}