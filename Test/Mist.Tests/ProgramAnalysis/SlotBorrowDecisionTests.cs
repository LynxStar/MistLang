using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;
using Action = Mist.ProgramAnalysis.Rules.OwnershipFlow.Action;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// The decisions a slot borrow rests on (ownership-v3 Requirement 7.3 to 7.6): which arguments are slot borrows and whether
/// <c>ref</c> was written before them, that a location's declared type is the parameter's exactly, what the flow does to an
/// owned slot it lends (a lease that forbids everything but a read, against which only a bare <c>ref</c> alias of the
/// location is no conflict) and that a copyable one is a write.
/// </summary>
[Trait("Tier", "1")]
public sealed class SlotBorrowDecisionTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly ClassType special;

    public SlotBorrowDecisionTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        special = Class("Special", new MemberModifiers { IsOwned = true });
        special.BaseType = session;
    }

    [Fact]
    public void ALocationOfAnotherTypeDiffersEvenWhereItWouldConvert()
    {
        Assert.True(SlotBorrowArguments.TypeDiffers(special, session));
        Assert.True(SlotBorrowArguments.TypeDiffers(f.Int32, session));
        Assert.False(SlotBorrowArguments.TypeDiffers(session, session));
    }

    [Fact]
    public void AFieldOfAGenericHolderIsDeclaredWithItsSubstitutedType()
    {
        var box = Class("Box", new MemberModifiers { IsOwned = true });
        var element = new TypeParameter("T", 0, box.Scope, box);
        box.TypeParametersList.Add(element);
        var value = Hold(box, "Value", element);
        var held = Local("b", box, OwnershipKind.Owned);
        var location = new MemberAccessExpression(HandBuiltModel.Node(), Ref(held), value.Name, session, member: new FieldResult(value, box, []));
        var optional = new UnionType([session, f.Void]);

        Assert.Same(session, SlotBorrowArguments.DeclaredType(location));
        Assert.False(SlotBorrowArguments.TypeDiffers(SlotBorrowArguments.DeclaredType(location), session));
        Assert.True(SlotBorrowArguments.TypeDiffers(SlotBorrowArguments.DeclaredType(location), optional));
    }

    [Fact]
    public void ANarrowedLocalIsDeclaredWithItsDeclaredType()
    {
        var optional = new UnionType([session, f.Void]);
        var n = Local("n", optional, OwnershipKind.Owned);
        var narrowed = new LocalReferenceExpression(HandBuiltModel.Node(), n, session);

        Assert.True(narrowed.IsNarrowed);
        Assert.Same(optional, SlotBorrowArguments.DeclaredType(narrowed));
        Assert.True(SlotBorrowArguments.TypeDiffers(SlotBorrowArguments.DeclaredType(narrowed), session));
    }

    [Theory]
    [InlineData(false, true, false, "Borrowed", true)]
    [InlineData(true, true, false, "Borrowed", false)]
    [InlineData(false, true, true, "Unrestricted", false)]
    [InlineData(false, true, false, "Unrestricted", false)]
    [InlineData(false, false, false, "Borrowed", false)]
    public void OnlyABorrowedRefParameterNeedsTheWrittenRef(bool written, bool isRef, bool isReadonly, string ownership, bool needs)
    {
        Assert.Equal(needs, SlotBorrowArguments.NeedsRef(written, new ParameterModifier(isReadonly, isRef, Enum.Parse<OwnershipKind>(ownership))));
    }

    [Fact]
    public void TheSitesOfACallAreItsBorrowedRefArgumentsWithTheirWrittenRef()
    {
        var rotate = Static("Rotate", f.Void, Parameter("s", session, OwnershipKind.Borrowed, isRef: true), Parameter("n", f.Int32, OwnershipKind.Unrestricted, isRef: true),
            Parameter("b", session, OwnershipKind.Borrowed));
        var s = Local("s", session, OwnershipKind.Owned);
        var n = Local("n", f.Int32);
        var b = Local("b", session, OwnershipKind.Owned);
        var call = new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), rotate), [Ref(s), Ref(n), Ref(b)], f.Void, rotate, [session, f.Int32, session])
        {
            WrittenRef = [false, true, false],
        };

        var site = Assert.Single(SlotBorrowArguments.Of(call, f.Clones()));
        Assert.Equal("s", site.Parameter.Name);
        Assert.False(site.WrittenRef);
        Assert.Same(session, site.ParameterType);
    }

    [Fact]
    public void ALocationIsReadUnderTheConversionTheBinderWrapsAroundIt()
    {
        var s = Local("s", special, OwnershipKind.Owned);
        var converted = new ImplicitConversionExpression(HandBuiltModel.Node(), Ref(s), session, []);

        _ = Assert.IsType<LocalReferenceExpression>(SlotBorrowArguments.Location(converted));
        Assert.Same(special, SlotBorrowArguments.DeclaredType(SlotBorrowArguments.Location(converted)));
    }

    [Fact]
    public void AnOwnedValueLentByBorrowedRefIsASlotBorrowAndACopyableOneAWrite()
    {
        var slot = new ParameterModifier(false, true, OwnershipKind.Borrowed);
        var s = Local("s", session, OwnershipKind.Owned);
        var n = Local("n", f.Int32);

        Assert.Equal(Action.SlotBorrow, OwnershipFlow.CallAction(Ref(s), slot));
        Assert.Equal(Action.Write, OwnershipFlow.CallAction(Ref(n), slot));
        Assert.True(OwnershipFlow.RequiresLive(Action.SlotBorrow));
        Assert.False(OwnershipFlow.RequiresLive(Action.Write));
    }

    [Theory]
    [InlineData("Slot", "Read", false)]
    [InlineData("Slot", "View", true)]
    [InlineData("Slot", "Freeze", true)]
    [InlineData("Slot", "Borrow", true)]
    [InlineData("Slot", "SlotBorrow", true)]
    [InlineData("Ref", "SlotBorrow", false)]
    [InlineData("ReadonlyRef", "SlotBorrow", true)]
    [InlineData("Frozen", "SlotBorrow", true)]
    [InlineData("Borrowed", "SlotBorrow", true)]
    [InlineData("Copied", "SlotBorrow", true)]
    public void ASlotLeaseForbidsAllButAReadAndAnyOtherLeaseForbidsASlotBorrow(string kind, string action, bool forbidden)
    {
        Assert.Equal(forbidden, OwnershipFlow.Forbids(Enum.Parse<OwnershipFlow.Lease>(kind), Enum.Parse<Action>(action), self: false));
    }

    [Fact]
    public void ASlotBorrowEndsAPinnedPlaceOrItsHolderButNotASibling()
    {
        var rig = Local("r", f.Rig, OwnershipKind.Owned);
        var first = Place.Of(rig).Child(f.First);
        var pin = new OwnershipFlow.Pin(first, Action.Freeze, Copied: false, ByLocation: false, Call: new object());

        Assert.True(OwnershipFlow.Changes(pin, first, Action.SlotBorrow, byLocation: false));
        Assert.True(OwnershipFlow.Changes(pin, Place.Of(rig), Action.SlotBorrow, byLocation: false));
        Assert.False(OwnershipFlow.Changes(pin, Place.Of(rig).Child(f.Second), Action.SlotBorrow, byLocation: false));
    }
}