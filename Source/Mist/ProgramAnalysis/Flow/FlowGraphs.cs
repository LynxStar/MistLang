using Mist.ProgramAnalysis.Content;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class FlowGraphs(
    ProgramModelClass? model = null,
    Func<object, object?, IReadOnlyList<LocalVariable>, FlowGraph>? build = null,
    bool weakRoots = false)
{
    private readonly ConditionalWeakTable<object, Body>? loose = weakRoots ? new() : null;

    private readonly ConcurrentDictionary<object, Body> held = new(ReferenceEqualityComparer.Instance);

    private readonly ConcurrentDictionary<object, Readings> readings = new(ReferenceEqualityComparer.Instance);

    private readonly ConditionalWeakTable<MistType, TypeInitializer> initializers = [];

    private readonly ConcurrentDictionary<ConcreteType, bool> synthesized = new(ReferenceEqualityComparer.Instance);

    private OwnershipResults? check;

    private object? checking;

    private Dictionary<object, object>? members;

    private ConstructorSignatures? constructors;

    private TaskElements? taskElements;

    private int making;

    public IEnumerable<SourceRoot> Bodies => model is null ? [] : SourceBodies.Of(model);

    public HandoverJudgments Handovers => model is null ? new HandoverJudgments() : LazyInitializer.EnsureInitialized(ref field, () => new HandoverJudgments());

    public FactValues FactValues { get; } = new();

    public CompoundAssignments Compounds { get; } = new();

    public Method UnknownDrop => LazyInitializer.EnsureInitialized(ref field, ReleaseCalls.NewUnknownDrop);

    public ThisEscapes ReceiverEscapes { get; } = new();

    public CloneDerivation Clones => model?.Clones ?? CloneDerivation.Empty;

    public LocalTiers Tiers => Check()?.Locals ?? LocalTiers.Declared;

    public ConstructorSignatures Constructors => constructors ?? ConstructorSignatures.Empty;
    public InstanceArrays InstanceArrays => LazyInitializer.EnsureInitialized(ref field, () => new InstanceArrays(Bodies, model is null ? [] : SourceTypes.Of(model)));

    public bool MayBeTask(Parameter parameter)
    {
        return model is null || LazyInitializer.EnsureInitialized(ref taskElements, () => new TaskElements(Bodies)).MayBeTask(parameter);
    }

    public void PublishConstructors(IReadOnlyList<MistType>? types = null, IEnumerable<object>? roots = null)
    {
        var program = model ?? throw new InvalidOperationException("Publishing constructor signatures requires a program.");
        _ = LazyInitializer.EnsureInitialized(ref constructors, () =>
            ConstructorSignatures.Publish(this, types ?? [.. SourceTypes.Of(program)], roots ?? SourceBodies.Of(program).Select(body => body.Root),
                program.Clones, program.TypeInterner, [.. SourceTypes.ExtensionsOf(program)]));
    }

    public TypeInitializer InitializerOf(MistType type)
    {
        return initializers.GetValue(type, static declared => new TypeInitializer(declared));
    }

    public FlowGraph GraphOf(object root)
    {
        return Of(root).Graph;
    }

    public OriginSurvey SurveyOf(object root, bool isClosure)
    {
        return model is null ? new OriginSurvey(ReceiverEscapes, root, isClosure) : ReadingsOf(root).Survey(ReceiverEscapes, root, isClosure);
    }

    public IEnumerable<ExitDrop> ExitsOf(object root, object? member, IEnumerable<ExitDrop> drops)
    {
        return model is null ? drops : ReadingsOf(root).Exits(member, Check() is not null, drops);
    }

    public bool SynthesizesDrop(ConcreteType type)
    {
        return model is null
            ? DropSynthesis.SynthesizesInChain(Clones, type)
            : synthesized.GetOrAdd(type, static (declared, clones) => DropSynthesis.SynthesizesInChain(clones, declared), Clones);
    }

    private Readings ReadingsOf(object root)
    {
        return readings.GetOrAdd(root, static _ => new Readings());
    }

    public OwnershipResults Checked(Func<OwnershipResults> check)
    {
        return model is null ? check() : LazyInitializer.EnsureInitialized(ref this.check, ref checking, () => Made(check));
    }

    // The check reads purity's promises, purity counts the drops a scope's exit runs, and the lifetime plan behind those asks
    // here for a local's Tier. So an ask the check makes of itself, on the thread that is making it, is answered with nothing.
    public OwnershipResults? Check()
    {
        return model is null || making == Environment.CurrentManagedThreadId ? null : check ?? OwnershipResults.Of(this, model);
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
        if(model is null)
        {
            return null;
        }

        members ??= SourceBodies.Of(model).Where(body => body.Member is not null)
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

        return loose is null ? held.GetOrAdd(root, body) : loose.GetOrAdd(root, body);
    }

    private FlowGraph Nested(object root, object? introducer, IReadOnlyList<LocalVariable> introduced)
    {
        return Built(root, introducer, introduced).Graph;
    }

    private Body? Known(object root)
    {
        if(loose is null)
        {
            return held.GetValueOrDefault(root);
        }

        return loose.TryGetValue(root, out var body) ? body : null;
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

        public OriginSurvey Survey(ThisEscapes escapes, object root, bool isClosure)
        {
            return LazyInitializer.EnsureInitialized(ref isClosure ? ref closure : ref whole, () => new OriginSurvey(escapes, root, isClosure));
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
}