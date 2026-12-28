using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Flow;

internal enum OwnershipReading
{
    Declared,
    Checked,
}

internal sealed record FlowIntroduction(object Body, object Owner, IReadOnlyList<LocalVariable> Parameters)
{
    public static FlowIntroduction? Of(object node)
    {
        return node switch
        {
            LambdaExpression lambda when BodyWalker.ScopeBody(lambda) is { } body => new(body, lambda, lambda.Parameters),
            LocalFunctionStatement function => new(function.Body, function, function.Parameters),
            AsyncBlockExpression block => new(block.Body, block, []),
            _ => null,
        };
    }
}

internal sealed class FlowGraphs
{
    private readonly Cache cache;
    private readonly OwnershipReading ownership;

    public FlowGraphs(ProgramModelClass? model = null, Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? build = null,
        bool weakRoots = false, OwnershipReading ownership = OwnershipReading.Checked)
        : this(new Cache(model, build, weakRoots), ownership, ConstructorSignatures.Empty)
    {
    }

    private FlowGraphs(Cache cache, OwnershipReading ownership, ConstructorSignatures constructors)
    {
        this.cache = cache;
        this.ownership = ownership;
        Constructors = constructors;
    }

    public FlowGraphs WithOwnership(OwnershipReading reading)
    {
        return ownership == reading ? this : new FlowGraphs(cache, reading, Constructors);
    }

    public IEnumerable<SourceRoot> Bodies => cache.Bodies;
    public HandoverJudgments Handovers => cache.Handovers;
    public FactValues FactValues => cache.FactValues;
    public IEmittedConversions? Emitted => cache.Model?.TypeInterner.Emitted;
    public CompoundAssignments Compounds => cache.Compounds;
    public Method UnknownDrop => cache.UnknownDrop;
    public ThisEscapes ReceiverEscapes => cache.ReceiverEscapes;
    public CloneDerivation Clones => cache.Clones;
    public ConstructorSignatures Constructors { get; }
    public InstanceArrays InstanceArrays => cache.InstanceArrays;
    public LocalTiers Tiers => Check()?.Locals ?? LocalTiers.Declared;

    public ConformanceFills FillsOf(ConcreteType type, TypeInterner interner)
    {
        return cache.Fills.GetOrAdd((type, interner), static (key, clones) => new ConformanceFills(clones, key.Type, key.Interner), Clones);
    }

    public StepHandoffs HandoffsOf(object site, Signatures? signatures = null)
    {
        return new StepHandoffs(this, site, signatures ?? Check()?.Signatures);
    }

    public OwnershipResults? Check()
    {
        return cache.Model is null || ownership == OwnershipReading.Declared ? null : cache.Check(this, cache.Model);
    }

    public OwnershipResults Checked(Func<OwnershipResults> check)
    {
        return cache.Checked(check);
    }

    public IEnumerable<ExitDrop> ExitsOf(object root, object? member, Func<LocalTiers, IEnumerable<ExitDrop>> drops)
    {
        var exits = drops(Tiers);
        return cache.Model is null ? exits : ReadingsOf(root).Exits(member, ownership, exits);
    }

    public bool MayBeTask(Parameter parameter)
    {
        return cache.MayBeTask(parameter);
    }

    public FlowGraphs WithConstructors(ConstructorSignatures constructors)
    {
        return new FlowGraphs(cache, ownership, constructors);
    }

    public TypeInitializer InitializerOf(MistType type)
    {
        return cache.Initializers.GetValue(type, static declared => new TypeInitializer(declared));
    }

    public FlowGraph GraphOf(object root)
    {
        return Of(root).Graph;
    }

    public LocalAssignments AssignmentsOf(object root)
    {
        return Of(root).Assignments.Value;
    }

    public NestedCalls NestedOf(object root)
    {
        return Of(root).Nested.Value;
    }

    public OriginSurvey SurveyOf(object root, bool isClosure)
    {
        return cache.Model is null ? new OriginSurvey(ReceiverEscapes, root, isClosure) : ReadingsOf(root).Survey(ReceiverEscapes, root, isClosure);
    }

    public bool SynthesizesDrop(ConcreteType type)
    {
        return cache.Model is null
            ? DropSynthesis.SynthesizesInChain(Clones, type)
            : cache.Synthesized.GetOrAdd(type, static (declared, clones) => DropSynthesis.SynthesizesInChain(clones, declared), Clones);
    }

    public object? MemberOf(object root)
    {
        return cache.MemberOf(root);
    }

    public void Register(object root)
    {
        _ = Of(root);
    }

    private Readings ReadingsOf(object root)
    {
        return cache.Readings.GetOrAdd(root, static _ => new Readings());
    }

    private Body Of(object root)
    {
        _ = cache.Introductions.Value.TryGetValue(root, out var introduction);
        return Built(root, introduction);
    }

    private Body Built(object root, FlowIntroduction? introduction)
    {
        // A detached body can also be read on its own. Its standalone graph cannot supply a closure's entry steps.
        var key = (object?)introduction ?? root;
        if(Known(key) is { } known)
        {
            return known;
        }

        var parameters = introduction?.Parameters ?? [];
        var body = new Body(root, Compounds, cache.Build is { } build
            ? build(root, introduction?.Owner, parameters)
            : FlowGraphBuilder.Build(root, introduction?.Owner, parameters, Nested));

        return cache.Loose is null ? cache.Held.GetOrAdd(key, body) : cache.Loose.GetOrAdd(key, body);
    }

    private FlowGraph Nested(FlowIntroduction introduction)
    {
        var registered = cache.Introductions.Value.GetOrAdd(introduction.Body, introduction);
        return Built(introduction.Body, registered).Graph;
    }

    private Body? Known(object root)
    {
        if(cache.Loose is null)
        {
            return cache.Held.GetValueOrDefault(root);
        }

        return cache.Loose.TryGetValue(root, out var body) ? body : null;
    }

    private sealed class Body(object root, CompoundAssignments compounds, FlowGraph graph)
    {
        public FlowGraph Graph { get; } = graph;
        public Lazy<LocalAssignments> Assignments { get; } = new(() => LocalAssignments.Of(root, graph));
        public Lazy<NestedCalls> Nested { get; } = new(() => new NestedCalls(graph, NestedBodies.Of(root, compounds)));
    }

    private sealed class Cache(ProgramModelClass? model, Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? build, bool weakRoots)
    {
        private OwnershipResults? check;

        private object? checking;

        private Dictionary<object, object>? members;

        private TaskElements? taskElements;

        public ProgramModelClass? Model { get; } = model;
        public Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? Build { get; } = build;
        public ConditionalWeakTable<object, Body>? Loose { get; } = weakRoots ? new() : null;

        public Lazy<ConditionalWeakTable<object, FlowIntroduction>> Introductions { get; } = new(() =>
        {
            var entries = new ConditionalWeakTable<object, FlowIntroduction>();
            if(model is not null)
            {
                foreach(var node in SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)))
                {
                    if(FlowIntroduction.Of(node) is { } introduction)
                    {
                        _ = entries.GetOrAdd(introduction.Body, introduction);
                    }
                }
            }

            return entries;
        });

        public ConcurrentDictionary<object, Body> Held { get; } = new(ReferenceEqualityComparer.Instance);

        public ConcurrentDictionary<object, Readings> Readings { get; } = new(ReferenceEqualityComparer.Instance);

        public ConditionalWeakTable<MistType, TypeInitializer> Initializers { get; } = [];

        public ConcurrentDictionary<(ConcreteType Type, TypeInterner Interner), ConformanceFills> Fills { get; } = new();

        public ConcurrentDictionary<ConcreteType, bool> Synthesized { get; } = new(ReferenceEqualityComparer.Instance);

        public IEnumerable<SourceRoot> Bodies => Model is null ? [] : SourceBodies.Of(Model);

        public HandoverJudgments Handovers => Model is null ? new HandoverJudgments() : LazyInitializer.EnsureInitialized(ref field, () => new HandoverJudgments());

        public FactValues FactValues { get; } = new();

        public CompoundAssignments Compounds { get; } = new();

        public Method UnknownDrop => LazyInitializer.EnsureInitialized(ref field, ReleaseCalls.NewUnknownDrop);

        public ThisEscapes ReceiverEscapes { get; } = new();

        public CloneDerivation Clones => Model?.Clones ?? CloneDerivation.Empty;

        public InstanceArrays InstanceArrays => LazyInitializer.EnsureInitialized(ref field, () => new InstanceArrays(Bodies, Model is null ? [] : SourceTypes.Of(Model)));

        public bool MayBeTask(Parameter parameter)
        {
            return Model is null || LazyInitializer.EnsureInitialized(ref taskElements, () => new TaskElements(Bodies)).MayBeTask(parameter);
        }

        public OwnershipResults Check(FlowGraphs graphs, ProgramModelClass program)
        {
            return check ?? OwnershipResults.Of(graphs, program);
        }

        public OwnershipResults Checked(Func<OwnershipResults> make)
        {
            if(checking is { } gate && Monitor.IsEntered(gate))
            {
                throw new InvalidOperationException("The ownership check must read declared ownership.");
            }

            return Model is null ? make() : LazyInitializer.EnsureInitialized(ref check, ref checking, make);
        }

        public object? MemberOf(object root)
        {
            if(Model is null)
            {
                return null;
            }

            members ??= SourceBodies.Of(Model).Where(body => body.Member is not null)
                .GroupBy(body => body.Root, ReferenceEqualityComparer.Instance).ToDictionary(group => group.Key!, group => group.First().Member!, ReferenceEqualityComparer.Instance);
            return members.GetValueOrDefault(root);
        }
    }

    private sealed class Readings
    {
        private readonly List<(object? Member, OwnershipReading Ownership, Replayed<ExitDrop> Drops)> exits = [];

        private OriginSurvey? whole;

        private OriginSurvey? closure;

        public OriginSurvey Survey(ThisEscapes escapes, object root, bool isClosure)
        {
            return LazyInitializer.EnsureInitialized(ref isClosure ? ref closure : ref whole, () => new OriginSurvey(escapes, root, isClosure));
        }

        public Replayed<ExitDrop> Exits(object? member, OwnershipReading ownership, IEnumerable<ExitDrop> drops)
        {
            lock(exits)
            {
                var known = exits.FindIndex(kept => ReferenceEquals(kept.Member, member) && kept.Ownership == ownership);
                if(known < 0)
                {
                    known = exits.Count;
                    exits.Add((member, ownership, new Replayed<ExitDrop>(drops)));
                }

                return exits[known].Drops;
            }
        }
    }
}