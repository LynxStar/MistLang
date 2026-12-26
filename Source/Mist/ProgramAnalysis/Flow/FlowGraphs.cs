using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Flow;

// A compile holds its bodies' graphs and the ownership check's results strongly under one weak entry
// for its model, ambient on the thread while analysis or emission runs so that a consumer handed only a body reaches them. A
// weak entry per body is a handle every collection visits, so only a body outside any compile gets one. Outside a compile
// nothing says which program a check was of, so it is made again on each ask and never kept.
internal sealed class FlowGraphs(Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? build = null)
{
    private static readonly ConditionalWeakTable<ProgramModelClass, FlowGraphs> Compiles = new();

    private static readonly FlowGraphs Unowned = new() { Loose = new() };

    private static readonly CloneDerivation NoClones = new([]);

    [ThreadStatic]
    private static FlowGraphs? entered;

    private readonly ConcurrentDictionary<object, Body> held = new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<object, Readings> readings = new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<ConcreteType, bool> synthesized = new(ReferenceEqualityComparer.Instance);

    private OwnershipResults? check;

    private object? checking;

    private Dictionary<object, object>? members;

    private ConstructorSignatures? constructors;

    private TaskElements? taskElements;

    private int making;

    private ConditionalWeakTable<object, Body>? Loose { get; init; }

    private ProgramModelClass? Model { get; init; }

    public static FlowGraphs Shared => entered ?? Unowned;

    public IEnumerable<SourceRoot> Bodies => Model is null ? [] : SourceBodies.Of(Model);

    public HandoverJudgments Handovers => Model is null ? new HandoverJudgments() : LazyInitializer.EnsureInitialized(ref field, () => new HandoverJudgments());

    public CloneDerivation Clones => Model?.Clones ?? NoClones;

    /// <summary>
    /// The type this compile gave a well-known name, or null where there is none. Spike (MIST-4560): the lowering writes
    /// tests of its own and has no bound node to take the boolean type from.
    /// </summary>
    public IMistType? WellKnown(WellKnownType named)
    {
        return Model?.FindType(named.Namespace, named.Name);
    }

    public ConstructorSignatures Constructors => constructors ?? ConstructorSignatures.Empty;
    public InstanceArrays InstanceArrays => LazyInitializer.EnsureInitialized(ref field, () => new InstanceArrays(Bodies, Model is null ? [] : SourceTypes.Of(Model)));

    public bool MayBeTask(Parameter parameter)
    {
        return Model is null || LazyInitializer.EnsureInitialized(ref taskElements, () => new TaskElements(Bodies)).MayBeTask(parameter);
    }

    public void PublishConstructors(ProgramModelClass model, IReadOnlyList<MistType>? types = null, IEnumerable<object>? roots = null)
    {
        _ = LazyInitializer.EnsureInitialized(ref constructors, () =>
            ConstructorSignatures.Publish(types ?? [.. SourceTypes.Of(model)], roots ?? SourceBodies.Of(model).Select(body => body.Root),
                model.Clones, model.TypeInterner, [.. SourceTypes.ExtensionsOf(model)]));
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        return Enter(Compiles.GetValue(model, static compiled => new FlowGraphs { Model = compiled }));
    }

    public static IDisposable Enter(FlowGraphs graphs)
    {
        var scope = new Scope(entered);
        entered = graphs;
        return scope;
    }

    public FlowGraph GraphOf(object root)
    {
        return Of(root).Graph;
    }

    public OriginSurvey SurveyOf(object root, bool isClosure)
    {
        return Model is null ? new OriginSurvey(root, isClosure) : ReadingsOf(root).Survey(root, isClosure);
    }

    public IEnumerable<ExitDrop> ExitsOf(object root, object? member, IEnumerable<ExitDrop> drops)
    {
        return Model is null ? drops : ReadingsOf(root).Exits(member, Check() is not null, drops);
    }

    public bool SynthesizesDrop(ConcreteType type)
    {
        return Model is null ? DropSynthesis.SynthesizesInChain(type) : synthesized.GetOrAdd(type, DropSynthesis.SynthesizesInChain);
    }

    private Readings ReadingsOf(object root)
    {
        return readings.GetOrAdd(root, static _ => new Readings());
    }

    public OwnershipResults Checked(Func<OwnershipResults> check)
    {
        return Loose is null ? LazyInitializer.EnsureInitialized(ref this.check, ref checking, () => Made(check)) : check();
    }

    // The check reads purity's promises, purity counts the drops a scope's exit runs, and the lifetime plan behind those asks
    // here for a local's Tier. So an ask the check makes of itself, on the thread that is making it, is answered with nothing.
    public OwnershipResults? Check()
    {
        return Model is null || making == Environment.CurrentManagedThreadId ? null : check ?? OwnershipResults.Of(Model);
    }

    private OwnershipResults Made(Func<OwnershipResults> check)
    {
        making = Environment.CurrentManagedThreadId;

        try
        {
            return check();
        }
        finally
        {
            making = 0;
        }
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

    public void Register(object root)
    {
        _ = Of(root);
    }

    private Body Of(object root)
    {
        if(Known(root) is { } known)
        {
            return known;
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(root))
        {
            switch(node)
            {
                case LambdaExpression lambda when((object?)lambda.Body ?? lambda.Result) is { } body:
                    _ = Built(body, lambda, lambda.Parameters);
                    break;
                case LocalFunctionStatement function:
                    _ = Built(function.Body, function, function.Parameters);
                    break;
                case AsyncBlockExpression asyncBlock:
                    _ = Built(asyncBlock.Body, asyncBlock, []);
                    break;
            }
        }

        return Built(root, null, []);
    }

    private Body Built(object root, object? introducer, IReadOnlyList<LocalVariable> introduced)
    {
        if(Known(root) is { } known)
        {
            return known;
        }

        var body = new Body(build is not null
            ? build(root, introducer, introduced)
            : FlowGraphBuilder.Build(root, introducer, introduced, Nested));

        return Loose is null ? held.GetOrAdd(root, body) : Loose.GetOrAdd(root, body);
    }

    private FlowGraph Nested(object root, object? introducer, IReadOnlyList<LocalVariable> introduced)
    {
        return Built(root, introducer, introduced).Graph;
    }

    private Body? Known(object root)
    {
        if(Loose is null)
        {
            return held.GetValueOrDefault(root);
        }

        return Loose.TryGetValue(root, out var body) ? body : null;
    }

    private sealed class Body(FlowGraph graph)
    {
        public FlowGraph Graph { get; } = graph;
    }

    // What a scope's exit drops depends on the ownership check, which answers nothing while it is being made, so a drop found
    // then is kept apart from one found with the check's answers.
    private sealed class Readings
    {
        private readonly List<(object? Member, bool Checked, Replayed<ExitDrop> Drops)> exits = [];

        private OriginSurvey? whole;

        private OriginSurvey? closure;

        public OriginSurvey Survey(object root, bool isClosure)
        {
            return LazyInitializer.EnsureInitialized(ref isClosure ? ref closure : ref whole, () => new OriginSurvey(root, isClosure));
        }

        public Replayed<ExitDrop> Exits(object? member, bool isChecked, IEnumerable<ExitDrop> drops)
        {
            lock(exits)
            {
                var known = exits.FindIndex(kept => ReferenceEquals(kept.Member, member) && kept.Checked == isChecked);
                if(known < 0)
                {
                    known = exits.Count;
                    exits.Add((member, isChecked, new Replayed<ExitDrop>(drops)));
                }

                return exits[known].Drops;
            }
        }
    }

    private sealed class Scope(FlowGraphs? outer) : IDisposable
    {
        public void Dispose()
        {
            entered = outer;
        }
    }
}