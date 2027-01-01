using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Helpers;

internal sealed class UsesFragments
{
    private readonly Dictionary<object, MemberSignature> members = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> getters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, MemberSignature> setters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<LocalVariable, Holder> tiers = new(ReferenceEqualityComparer.Instance);

    public UsesFragments()
    {
        Meter = Struct("Meter", default);
        Hits = OwnedSlotFragments.Hold(Meter, "Hits", F.Int32);
        Gauge = OwnedSlotFragments.Class("Gauge", new MemberModifiers { IsOwned = true });
        V = OwnedSlotFragments.Hold(Gauge, "V", F.Int32);
        Stats = OwnedSlotFragments.Hold(Gauge, "Stats", Meter);
        Label = OwnedSlotFragments.Hold(Gauge, "Label", Text);
        Inner = OwnedSlotFragments.Hold(Gauge, "Inner", F.Engine);
        Seen = OwnedSlotFragments.Hold(Gauge, "Seen", Top);
        Blade = Struct("Blade", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(Blade, "Core", F.Engine);
        Drop = new Method("Drop", F.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = F.Model.Type("Task<>") };
    }

    public OwnedSlotFragments F { get; } = new();

    public StructType Meter { get; }

    public Field Hits { get; }

    public ClassType Gauge { get; }

    public Field V { get; }

    public Field Stats { get; }

    public Field Label { get; }

    public Field Inner { get; }

    public Field Seen { get; }

    public StructType Blade { get; }

    public Method Drop { get; }

    public Holder This { get; set; } = Holder.Borrowed;

    public ClassType Text => F.Model.Type("String");

    public ClassType Top => F.Model.Type("Object");

    public IMistType Pending => F.Model.Interner.GetOrCreateConstructedType(F.Model.Type("Task<>"), [F.Int32]);

    public static StructType Struct(string name, MemberModifiers modifiers)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = modifiers with { Accessibility = Accessibility.Public },
        };
    }

    public LocalVariable Local(string name, IMistType type, Holder tier = Holder.Owner)
    {
        var local = new LocalVariable(name, type);
        tiers[local] = tier;
        return local;
    }

    public LocalVariable Written(string name, IMistType type, string tier)
    {
        var local = new LocalVariable(name, type) { Parameter = Taking(tier, type) };
        tiers[local] = BodyTiers.Written(local) ?? Holder.Owner;
        return local;
    }

    public Method Method(MemberType? owner, string name, IMistType returns, ThisTier level, MemberModifiers modifiers = default, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers) { DeclaringType = owner };
        members[method] = new MemberSignature(level, [], false, []);
        return method;
    }

    public Method Static(string name, IMistType returns, params Parameter[] parameters)
    {
        return Method(Gauge, name, returns, ThisTier.None, new MemberModifiers { IsStatic = true }, parameters);
    }

    public Property Property(MemberType owner, string name, IMistType type, ThisTier getter, ThisTier setter = ThisTier.Borrowed)
    {
        var property = new Property(name, type, default) { DeclaringType = owner };
        getters[property] = new MemberSignature(getter, [], false, []);
        setters[property] = new MemberSignature(setter, [], false, []);
        return property;
    }

    public Indexer Indexer(MemberType owner, ThisTier getter, params Parameter[] parameters)
    {
        var indexer = new Indexer(F.Int32, parameters.Length == 0 ? [new Parameter("i", F.Int32)] : [.. parameters], default) { DeclaringType = owner };
        getters[indexer] = new MemberSignature(getter, [], false, []);
        return indexer;
    }

    public void Signs(object member, ThisTier level, bool keepsReadonly = false)
    {
        members[member] = new MemberSignature(level, [], false, []) { Readonly = keepsReadonly };
    }

    public static Parameter Taking(string tier, IMistType type)
    {
        return new Parameter("p", type, tier == "borrowed ref" ? new ParameterModifier(false, true, OwnershipKind.Borrowed) : LendFragments.Tier(tier));
    }

    public static LocalReferenceExpression Ref(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    public static InvocationExpression Call(Method method, Expression? receiver, params Expression[] arguments)
    {
        return CloneFragments.Call(method, receiver, 0, arguments);
    }

    public static MemberAccessExpression Get(Expression receiver, Property property, bool isConditional = false)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type, isConditional: isConditional, member: new PropertyResult(property, receiver.Type, []));
    }

    public static NewExpression New(IMistType type, Constructor? constructor, Expression[] arguments, params ObjectInitializerAssignment[] entries)
    {
        return new NewExpression(HandBuiltModel.Node(), type, arguments, constructor, entries, [.. (constructor?.ParametersList ?? []).Select(parameter => parameter.Type)]);
    }

    public InvocationExpression Await(Expression task)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), task, "Drop", F.Int32), [], F.Int32, Drop, []);
    }

    public BodyView View(params object[] roots)
    {
        return BodyView.Over(new FlowGraphs(HandBuiltModel.CreateModel()),
            roots, local => tiers.GetValueOrDefault(local, Holder.Owner), This, new Signatures(members, getters, setters), new CloneDerivation([.. F.Types, Gauge, Meter, Blade]));
    }

    public Stands Operand(object node, object? root = null)
    {
        return UsesTable.Operand(node, View(root ?? node));
    }

    public string Stood(object node, object? root = null)
    {
        var stands = Operand(node, root);

        return string.Join(' ', stands.Places.Select(Name).Prepend($"{stands.As}"));
    }

    public ImmutableArray<Call> At(object node, object? root = null, FlowStepKind kind = FlowStepKind.Evaluate)
    {
        return UsesTable.Of(new FlowStep(kind, node), View(root ?? node));
    }

    public List<Refusal> Walk(Expression root)
    {
        var view = View(root);
        var walk = new OwnershipWalk(step => UsesTable.Of(step, view));
        var solution = FlowSolution<OwnershipState>.Solve(FlowGraphBuilder.Build(root), walk, OwnershipState.Empty);
        var refused = new List<Refusal>();

        solution.Replay((state, step) => refused.AddRange(walk.Judge(state, step).Uses));

        return refused;
    }

    public static string[] Uses(Call call)
    {
        return [.. call.Uses.Select(use => $"{Name(use.Place)}:{use.Action}")];
    }

    public static string[] Uses(ImmutableArray<Call> calls)
    {
        return [.. calls.SelectMany(Uses)];
    }

    public static RowReason[] Refused(ImmutableArray<Call> calls)
    {
        return [.. calls.SelectMany(call => call.Refused).Select(refusal => refusal.Reason)];
    }

    public static string Name(Place place)
    {
        var root = place.Root is LocalVariable local ? local.Name : ReferenceEquals(place.Root, BodyView.ThisRoot) ? "this" : "tmp";

        return string.Join('.', place.Path.Select(step => step switch
        {
            Field field => field.Name,
            Property property => property.Name,
            var index => $"{index}",
        }).Prepend(root));
    }
}