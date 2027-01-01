using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// Where two bases of the receiver's abstract close a member's declaring abstract with different slots, the
/// receiver's own slot is the one the path the binder selected forwards (runtime-dependent-values Requirement 7.6).
/// </summary>
[Trait("Tier", "1")]
public sealed class SelectedPathSlotDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly FlowGraphs graphs = new();
    private readonly FactReading reading;
    private readonly AbstractType root;
    private readonly AbstractType leaf;
    private readonly TypeParameter a;
    private readonly TypeParameter b;
    private readonly ConstructedType closing;
    private readonly IReadOnlyList<ConstructedType> direct;
    private readonly IReadOnlyList<ConstructedType> throughMiddle;

    public SelectedPathSlotDecisionTests()
    {
        reading = new FactReading(graphs);
        root = Abstract("IBase<>", "N");
        var middle = Abstract("IMiddle<>", "M");
        leaf = Abstract("ILeaf<>", "A");
        a = leaf.TypeParametersList[0];
        b = new TypeParameter("B", 1, leaf.Scope, leaf) { IsDependent = true, Domain = slots.ZeroOrPositive };
        leaf.TypeParametersList.Add(b);
        var inherited = slots.Closed(root, middle.TypeParametersList[0]);
        var nearer = slots.Closed(middle, b);
        var own = slots.Closed(root, a);
        middle.BaseAbstractTypes.Add(inherited);
        leaf.BaseAbstractTypes.Add(nearer);
        leaf.BaseAbstractTypes.Add(own);
        closing = slots.Closed(leaf, UnknownType.Instance, UnknownType.Instance);
        direct = [own];
        throughMiddle = [nearer, inherited];
    }

    private IMistType Unknown => slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);

    private TypeParameter Slot => root.TypeParametersList[0];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMarkedSlotIsTheOneTheSelectedPathForwards(bool viaMiddle)
    {
        var receiver = HandBuiltRefinements.Local(closing, "m");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);

        _ = OwnSlots.Mark(receiver, slots.ArrayOf(Slot), slots.ArrayOf(Unknown), owned, viaMiddle ? throughMiddle : direct);

        Assert.Same(viaMiddle ? b : a, Assert.Single(owned).Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThroughAConstraintTheSlotIsTheOneThePathPastItsHeadForwards(bool viaMiddle)
    {
        var constrained = new TypeParameter("T", 0, new Scope(null), null);
        constrained.ConstraintsList.Add(new TypeConstraint(closing));
        var receiver = HandBuiltRefinements.Local(constrained, "m");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);
        IReadOnlyList<ConstructedType> path = [closing, .. viaMiddle ? throughMiddle : direct];
        var method = new Method("Make", slots.ArrayOf(Slot), [], new MemberModifiers()) { DeclaringType = root };
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = path };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, slots.ArrayOf(Unknown), member: new MethodGroupResult([method], paths));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], slots.ArrayOf(Unknown), method, []);

        _ = OwnSlots.Mark(receiver, slots.ArrayOf(Slot), slots.ArrayOf(Unknown), owned, path);

        Assert.Same(viaMiddle ? b : a, Assert.Single(owned).Value);
        Assert.Same(viaMiddle ? b : a, OwnSlots.Read(call, 1)?.Member is TypeResult { Type: var slot } ? slot : null);
    }

    [Fact]
    public void WithoutAPathTwoClosingsThatDisagreeNameNoSlot()
    {
        var receiver = HandBuiltRefinements.Local(closing, "m");
        var owned = new Dictionary<SlotCapture, TypeParameter>(ReferenceEqualityComparer.Instance);
        var target = slots.ArrayOf(Unknown);

        Assert.Same(target, OwnSlots.Mark(receiver, slots.ArrayOf(Slot), target, owned));
        Assert.Empty(owned);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallsResultSlotIsTheOneItsRecordedPathForwards(bool viaMiddle)
    {
        var receiver = HandBuiltRefinements.Local(closing, "m");
        var method = new Method("Make", slots.ArrayOf(Slot), [], new MemberModifiers()) { DeclaringType = root };
        var paths = new Dictionary<Method, IReadOnlyList<ConstructedType>> { [method] = viaMiddle ? throughMiddle : direct };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, slots.ArrayOf(Unknown), member: new MethodGroupResult([method], paths));
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], slots.ArrayOf(Unknown), method, []);

        Assert.Same(viaMiddle ? b : a, OwnSlots.Read(call, 1)?.Member is TypeResult { Type: var slot } ? slot : null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnArgumentIsProvenAgainstTheSelectedPathsSlotOnly(bool viaMiddle)
    {
        var first = slots.Capture(new LocalVariable("n", slots.Int));
        var n = graphs.FactValues.Create(slots.Int, "n", HandBuiltModel.Node());
        var other = graphs.FactValues.Create(slots.Int, "other", HandBuiltModel.Node());
        var m = new LocalVariable("m", closing);
        var receiver = HandBuiltRefinements.Read(m);
        var held = graphs.FactValues.Create(closing, "m", HandBuiltModel.Node());
        var bindings = Bindings.Empty.Set(first, n).Set(m, held).Set(Holder(held, a), n).Set(Holder(held, b), other);
        var state = FactState.Empty with { Bindings = bindings, Results = ImmutableDictionary<object, Term>.Empty.SetItem(receiver, new Term(held)) };
        var meeting = new SlotMeeting([first], Receiver: receiver) { Declared = slots.ArrayOf(Slot), Path = viaMiddle ? throughMiddle : direct };

        var unproven = SlotIdentity.Judge(state, slots.Create(first), slots.ArrayOf(Unknown), reading, meeting: meeting);

        Assert.Equal(viaMiddle ? ("n", "m.B") : (null, null), (unproven?.Left, unproven?.Right));
    }

    [Fact]
    public void AResultHeldAsAnAbstractsClosingKeepsTheReceiversOwnSlot()
    {
        var box = Abstract("IBox<>", "K");
        var single = slots.Closed(root, UnknownType.Instance);
        var result = slots.Closed(box, Unknown);
        var boxed = new Property("Boxed", slots.Closed(box, Slot), new MemberModifiers()) { DeclaringType = root };
        var receiver = HandBuiltRefinements.Local(single, "m");
        var reached = new MemberAccessExpression(HandBuiltModel.Node(), receiver, boxed.Name, result, member: new PropertyResult(boxed, root, []));
        var owner = graphs.FactValues.Create(single, "m", HandBuiltModel.Node());
        var made = graphs.FactValues.Create(result, "m.Boxed", HandBuiltModel.Node());
        var kept = graphs.FactValues.Create(slots.Int, "kept", HandBuiltModel.Node());
        var state = FactState.Empty with
        {
            Bindings = Bindings.Empty.Set(new MemberHolder(owner, new AbstractSlot(Slot, single.FullyQualifiedName)), kept),
            Results = ImmutableDictionary<object, Term>.Empty.SetItem(receiver, new Term(owner)),
        };
        var holder = new MemberHolder(made, new AbstractSlot(box.TypeParametersList[0], result.FullyQualifiedName));

        Assert.Same(kept, SlotReads.Created(state, reached, new Term(made), reading).Bindings.Get(holder));
        Assert.Null(SlotReads.Created(state with { Results = ImmutableDictionary<object, Term>.Empty }, reached, new Term(made), reading).Bindings.Get(holder));
    }

    private MemberHolder Holder(Value held, TypeParameter slot)
    {
        return new MemberHolder(held, new AbstractSlot(slot, closing.FullyQualifiedName));
    }

    private AbstractType Abstract(string name, string slot)
    {
        return (AbstractType)HandBuiltSlots.Generic(new AbstractType(name, "Probe", new Scope(null), null, null), slot, slots.ZeroOrPositive);
    }
}