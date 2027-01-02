using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// Which unknown dependent slot of a selected member nothing carries (runtime-dependent-values Requirements 8.3 and
/// 11.8), and the source type its refusal shows.
/// </summary>
[Trait("Tier", "1")]
public sealed class SlotCarrierDecisionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly SlotFacts facts;
    private readonly MemberType ring;
    private readonly MemberType bag = HandBuiltModel.Class("Bag<>");
    private readonly UnknownValueType unknown;

    public SlotCarrierDecisionTests()
    {
        facts = new SlotFacts(slots.Refinements.Built.Interner);
        ring = HandBuiltSlots.Generic(HandBuiltModel.Class("Ring<>"), "Capacity", slots.Int);
        bag.TypeParametersList.Add(new TypeParameter("T", 0, bag.Scope, bag));
        unknown = new UnknownValueType(slots.Int);
    }

    private sealed class Use : ISlotUse
    {
        public List<IMistType> Closed { get; } = [];
        public Dictionary<IMistType, IMistType> Closing { get; } = new(ReferenceEqualityComparer.Instance);
        public bool IsStatic { get; init; }
        public bool HasReceiver { get; init; } = true;
        public bool NamesType { get; init; }
        public IMistType? BlockReceiver { get; init; }
        public IReadOnlyList<ITypeParameter> BlockSlots { get; init; } = [];
        public IReadOnlyList<ITypeParameter> MethodSlots { get; init; } = [];
        public IReadOnlyList<IParameter> Inputs { get; init; } = [];

        public IMistType CloseBlock(IMistType subject)
        {
            return CloseMethod(subject);
        }

        public IMistType CloseMethod(IMistType subject)
        {
            Closed.Add(subject);
            return Closing.GetValueOrDefault(subject, subject);
        }
    }

    private IMistType Shape(string shape, TypeParameter slot)
    {
        var direct = slots.Closed(ring, slot);
        return shape switch
        {
            "direct" => direct,
            "enclosing" => new ConstructedType(new ClassType("Inner", ring.NamespaceName, ring.Scope, ring, null), [], direct),
            "nested" => slots.Closed(bag, direct),
            "result" => slots.Refinements.Built.Interner.GetOrCreateFunctionType([], direct),
            "bare" => slot,
            "owned" => slots.Refinements.Built.Interner.GetOrCreateQualifiedType(direct, OwnershipKind.Owned),
            "refined" => HandBuiltModel.Refined(direct),
            "spread" => new SpreadType(direct),
            "alias" => new TypeAlias("Held", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = direct },
            _ => slots.Int,
        };
    }

    [Theory]
    [InlineData("direct", false, true, false, false)]
    [InlineData("direct", true, true, false, true)]
    [InlineData("direct", false, false, false, true)]
    [InlineData("direct", false, true, true, true)]
    [InlineData("nested", false, true, false, true)]
    [InlineData("enclosing", false, true, false, true)]
    public void OnlyAnInstanceMemberReadsTheSlotItsReceiverCarriesDirectly(string shape, bool isStatic, bool hasReceiver, bool namesType, bool refused)
    {
        var n = slots.Dependent("N");
        var receiver = Shape(shape, n);
        var source = slots.Closed(ring, slots.Closed(bag, unknown));
        var use = new Use
        {
            IsStatic = isStatic,
            HasReceiver = hasReceiver,
            NamesType = namesType,
            BlockReceiver = receiver,
            BlockSlots = [n],
            Closing = { [n] = unknown, [receiver] = source },
        };

        var refusal = SlotCarriers.FirstUncarried(use, readsArguments: true, facts);

        Assert.Equal(refused, refusal is not null);
        if(refusal is not null)
        {
            Assert.Same(n, refusal.Parameter);
            Assert.Same(slots.Closed(ring, slots.Closed(bag, UnknownType.Instance)), refusal.Shown);
        }
    }

    [Theory]
    [InlineData("direct", true, false)]
    [InlineData("enclosing", true, false)]
    [InlineData("nested", true, true)]
    [InlineData("result", true, true)]
    [InlineData("bare", true, true)]
    [InlineData("direct", false, true)]
    [InlineData("other", false, false)]
    [InlineData("owned", true, true)]
    [InlineData("refined", true, true)]
    [InlineData("spread", true, true)]
    [InlineData("alias", false, false)]
    public void AnArgumentCarriesASlotOfItsClosingOrOfAnEnclosingOneWhereArgumentsAreRead(string shape, bool readsArguments, bool refused)
    {
        var n = slots.Dependent("N");
        var use = new Use { MethodSlots = [n], Inputs = [new Parameter("a", slots.Int), new Parameter("b", Shape(shape, n))], Closing = { [n] = UnknownType.Instance } };

        Assert.Equal(refused ? n : null, SlotCarriers.FirstUncarried(use, readsArguments, facts)?.Parameter);
    }

    [Fact]
    public void TheFirstUncarriedSlotIsRefusedWithTheBlocksAheadOfTheMethods()
    {
        var (known, first, second, unused, third, fourth) = (slots.Dependent("K"), slots.Dependent("A"), slots.Dependent("B"), slots.Dependent("U"), slots.Dependent("C"), slots.Dependent("D"));
        var closing = new Dictionary<IMistType, IMistType> { [first] = unknown, [second] = unknown, [unused] = unknown, [third] = unknown, [fourth] = unknown };
        var receiver = slots.Closed(bag, Shape("direct", first));

        string? refusedOf(params TypeParameter[] block)
        {
            var use = new Use
            {
                BlockReceiver = receiver,
                BlockSlots = block,
                MethodSlots = [known, unused, third, fourth],
                Inputs = [new Parameter("d", Shape("direct", fourth)), new Parameter("c", Shape("direct", third)), new Parameter("k", Shape("direct", known))],
            };
            foreach(var (slot, value) in closing)
            {
                use.Closing[slot] = value;
            }

            return SlotCarriers.FirstUncarried(use, readsArguments: false, facts)?.Parameter.Name;
        }

        Assert.Equal("A", refusedOf(known, first, second));
        Assert.Equal("B", refusedOf(second, first));
        Assert.Equal("C", refusedOf(known));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AnOrdinarySlotAndAPackAreNeverClosed(bool dependent, bool pack)
    {
        var slot = slots.Dependent("N");
        slot.IsDependent = dependent;
        slot.PackKind = pack ? TypePackKind.Unbracketed : TypePackKind.None;
        var receiver = slots.Closed(bag, slot);
        var use = new Use { BlockReceiver = receiver, BlockSlots = [slot], MethodSlots = [slot], Inputs = [new Parameter("a", receiver)], Closing = { [slot] = unknown } };

        Assert.Null(SlotCarriers.FirstUncarried(use, readsArguments: false, facts));
        Assert.Empty(use.Closed);
    }

    [Fact]
    public void AnUnknownValueIsShownAsUnknownThroughArgumentsEnclosingTypesAndFunctions()
    {
        var interner = slots.Refinements.Built.Interner;
        var top = UnknownType.Instance;
        var inner = new ClassType("Inner<>", ring.NamespaceName, ring.Scope, ring, null);
        inner.TypeParametersList.Add(new TypeParameter("T", 0, inner.Scope, inner));
        var held = interner.GetOrCreateConstructedType(inner, [slots.Closed(ring, unknown)], slots.Closed(ring, unknown));
        var shown = interner.GetOrCreateConstructedType(inner, [slots.Closed(ring, top)], slots.Closed(ring, top));
        var tuple = interner.GetOrCreateTupleType([unknown, slots.Int]);

        Assert.Same(top, SlotCarriers.Shown(unknown, facts));
        Assert.Same(shown, SlotCarriers.Shown(held, facts));
        Assert.Same(tuple, SlotCarriers.Shown(tuple, facts));
        foreach(var pure in new[] { false, true })
        {
            Assert.Same(
                interner.GetOrCreateFunctionType([shown, slots.Int], slots.Closed(ring, top), pure),
                SlotCarriers.Shown(interner.GetOrCreateFunctionType([held, slots.Int], slots.Closed(ring, unknown), pure), facts));
        }
    }
}