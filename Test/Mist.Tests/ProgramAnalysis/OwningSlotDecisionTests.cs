using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Only an Owning_Slot can be lent as <c>borrowed ref</c> (ownership-v3 Requirement 7.4 and 7.5): an owned root, a slot borrow
/// and an untiered copyable local own their location; a borrowed root owns only its fields; a lease of any other tier, a
/// field of an ordinary type, a static field, an array element and a computed value own nothing; <c>this</c> is not a slot.
/// </summary>
[Trait("Tier", "1")]
public sealed class OwningSlotDecisionTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly ThisTiers tiers = new();

    public OwningSlotDecisionTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
    }

    [Theory]
    [InlineData("Owned", false)]
    [InlineData("SlotLease", false)]
    [InlineData("Owned", true)]
    [InlineData("Borrowed", true)]
    [InlineData("SlotLease", true)]
    public void AnOwningRootLendsItsSlot(string tier, bool throughField)
    {
        Assert.Null(OwningSlots.Why(Root(SlotStart.Local, Tier(tier), throughField)));
    }

    [Fact]
    public void AFieldOfThisAtBorrowedIsAnOwningSlot()
    {
        Assert.Null(OwningSlots.Why(Root(SlotStart.This, RootTier.Borrowed, throughField: true)));
    }

    [Fact]
    public void AnUntieredCopyableLocalOwnsItsLocation()
    {
        Assert.Null(OwningSlots.Why(new SlotRoot(SlotStart.Local, "n", null, Copyable: true, [])));
    }

    [Theory]
    [InlineData("Borrowed", false, "the location of a 'borrowed' binding holds a lease, so only its fields can be lent")]
    [InlineData("Frozen", true, "it is reached through a frozen lease, which holds no ownership")]
    [InlineData("ReadonlyRef", false, "it is reached through a readonly ref lease, which holds no ownership")]
    [InlineData("Copied", true, "it is reached through a readonly ref lease, which holds no ownership")]
    [InlineData("None", false, "it is reached through a binding that holds no ownership")]
    public void ALeaseLendsNoSlot(string tier, bool throughField, string reason)
    {
        Assert.Equal(reason, OwningSlots.Why(Root(SlotStart.Local, Tier(tier), throughField)));
    }

    [Fact]
    public void AFieldOfThisInAGetterIsNoOwningSlot()
    {
        Assert.Equal("it is reached through a readonly ref lease, which holds no ownership", OwningSlots.Why(Root(SlotStart.This, RootTier.ReadonlyRef, throughField: true)));
    }

    [Theory]
    [InlineData("This", "'this' itself is not a slot; lend one of its fields")]
    [InlineData("StaticField", "a static field owns nothing")]
    [InlineData("Element", "an element of an array owns nothing")]
    [InlineData("Computed", "it is not a storage location")]
    [InlineData("RefCall", "the reference it returns names no owning slot")]
    public void StorageThatOwnsNothingLendsNoSlot(string start, string reason)
    {
        Assert.Equal(reason, OwningSlots.Why(new SlotRoot(Enum.Parse<SlotStart>(start), "x", RootTier.Owned, Copyable: false, [])));
    }

    [Fact]
    public void AFieldOfAnOrdinaryTypeOwnsNothingEvenUnderAnOwnedRoot()
    {
        var root = new SlotRoot(SlotStart.Local, "h.Count", RootTier.Owned, Copyable: false, [new SlotStep(f.Count, f.Counter)]);

        Assert.Equal("a field of an ordinary type owns nothing", OwningSlots.Why(root));
    }

    [Fact]
    public void ARefReturnLendsTheSlotsItNames()
    {
        var owned = Root(SlotStart.Local, RootTier.Owned, throughField: true);
        var frozen = Root(SlotStart.Local, RootTier.Frozen, throughField: true);

        Assert.Null(OwningSlots.Why(new SlotRoot(SlotStart.RefCall, "m.Counter()", null, Copyable: false, []) { Aliases = [owned] }));
        Assert.NotNull(OwningSlots.Why(new SlotRoot(SlotStart.RefCall, "m.Counter()", null, Copyable: false, []) { Aliases = [owned, frozen] }));
    }

    [Fact]
    public void ASlotBorrowParameterIsASlotLeaseRoot()
    {
        var s = Bound(Parameter("s", session, OwnershipKind.Borrowed, isRef: true));

        Assert.Null(OwningSlots.Why(Of(Ref(s))));
    }

    [Fact]
    public void ABorrowedParameterLendsOnlyItsFields()
    {
        var b = Bound(Parameter("b", session, OwnershipKind.Borrowed));

        Assert.NotNull(OwningSlots.Why(Of(Ref(b))));
        Assert.Null(OwningSlots.Why(Of(Access(Ref(b), next))));
    }

    [Theory]
    [InlineData("a member's context-clause binding", false, "the location of a 'borrowed' binding holds a lease, so only its fields can be lent")]
    [InlineData("a member's context-clause binding", true, null)]
    [InlineData("a with-block binding", false, "the location of a 'borrowed' binding holds a lease, so only its fields can be lent")]
    public void AContextBindingIsABorrowedBindingThatLendsOnlyItsFields(string binding, bool throughField, string? expected)
    {
        var ctx = new LocalVariable("ctx", session) { IsContextBound = true, IsClauseBound = binding == "a member's context-clause binding" };

        Assert.Equal(expected, OwningSlots.Why(Of(throughField ? Access(Ref(ctx), next) : Ref(ctx))));
    }

    [Fact]
    public void AFrozenParametersFieldIsNoOwningSlot()
    {
        var c = Bound(Parameter("c", session, OwnershipKind.Frozen));

        Assert.Equal("it is reached through a frozen lease, which holds no ownership", OwningSlots.Why(Of(Access(Ref(c), next))));
    }

    [Fact]
    public void ARefLocalIsTheLocationItAliases()
    {
        var owner = Local("o", session, OwnershipKind.Owned);
        var lease = Bound(Parameter("c", session, OwnershipKind.Frozen));
        var alias = new LocalVariable("r", session) { IsRef = true };
        var leased = new LocalVariable("q", session) { IsRef = true };
        var body = HandBuiltModel.Block(Declare(alias, Access(Ref(owner), next)), Declare(leased, Access(Ref(lease), next)));

        Assert.Null(OwningSlots.Why(Of(Ref(alias), body)));
        Assert.NotNull(OwningSlots.Why(Of(Ref(leased), body)));
    }

    [Fact]
    public void AnArrayElementOwnsNothing()
    {
        var counts = Local("counts", f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [f.Int32, f.Model.Interner.GetOrCreateUnknownValue(f.Int32)]));
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(counts), HandBuiltModel.Literal(f.Int32, 0L), f.Int32);

        Assert.Equal("an element of an array owns nothing", OwningSlots.Why(Of(element)));
    }

    [Fact]
    public void AFieldOfThisUnderADeclaredFrozenTierIsNoOwningSlot()
    {
        var frozen = new Method("Look", f.Void, [], DeclarationFragments.Public) { DeclaringType = session, DeclaredThisTier = ThisTier.Frozen };

        Assert.Equal("it is reached through a frozen lease, which holds no ownership", OwningSlots.Why(SlotRoot.Of(Access(This(session), next), LocalOwnership.Empty, tiers, frozen, root: null)));
    }

    [Fact]
    public void AReadonlyFieldOfAFrozenLeaseIsNoOwningSlotLikeAnyOtherField()
    {
        var c = Bound(Parameter("c", session, OwnershipKind.Frozen));
        var fixedNext = new Field("Fixed", session, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = session };
        session.FieldsList.Add(fixedNext);

        Assert.Equal("it is reached through a frozen lease, which holds no ownership", OwningSlots.Why(Of(Access(Ref(c), fixedNext))));
        Assert.Equal("it is reached through a frozen lease, which holds no ownership", OwningSlots.Why(Of(Access(Ref(c), next))));
    }

    [Fact]
    public void ACallResultAndAStaticFieldAreNoOwningSlots()
    {
        var make = Static("Make", session);

        Assert.Equal("it is not a storage location", OwningSlots.Why(Of(Access(Call(make), next))));
        Assert.Equal("a static field owns nothing", OwningSlots.Why(Of(Access(new TypeReferenceExpression(HandBuiltModel.Node(), session), SharedField(session)))));
    }

    private static RootTier? Tier(string tier)
    {
        return tier == "None" ? null : Enum.Parse<RootTier>(tier);
    }

    private SlotRoot Root(SlotStart start, RootTier? tier, bool throughField)
    {
        return new SlotRoot(start, "s", tier, Copyable: false, throughField ? [new SlotStep(next, session)] : []);
    }

    private SlotRoot Of(Expression location, object? root = null)
    {
        return SlotRoot.Of(location, LocalOwnership.Empty, tiers, member: null, root);
    }

    private static Field SharedField(ClassType holder)
    {
        var field = new Field("Shared", holder, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true }) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return field;
    }
}