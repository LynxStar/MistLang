using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 10.1's rule for a field, over hand-built bodies: while a local leasing an owned field is live,
/// nothing replaces the field or an ancestor slot of it, no call or setter writes it through its holder, and the holder is
/// neither moved nor lent mutably, each refused once where it happens, whichever root the holder is reached through.
/// </summary>
[Trait("Tier", "2")]
public sealed class FieldLeaseRefusalTests
{
    private readonly FieldLeaseFragments g = new();

    [Theory]
    [InlineData("stores the field", "MIST0229")]
    [InlineData("replaces the field", "MIST0229")]
    [InlineData("takes the field", "MIST0229")]
    [InlineData("swaps the field", "MIST0229")]
    [InlineData("calls a member that writes it", "MIST0235")]
    [InlineData("calls that member bare", "MIST0235")]
    [InlineData("calls a member whose setter writes it", "MIST0235")]
    [InlineData("sets a property that writes it", "MIST0235")]
    [InlineData("lends the holder borrowed", "MIST0234")]
    [InlineData("passes the holder to a borrowed constructor parameter", "MIST0234")]
    [InlineData("moves the holder", "MIST0229")]
    public void WhileAFieldLeaseOfThisIsLiveNothingReplacesTheField(string change, string refusal)
    {
        var s = Local("s", g.F.Engine, infers: true);
        var e = Local("e", g.F.Engine, OwnershipKind.Owned);
        var at = new ThisExpression(HandBuiltModel.Node(37), g.Car);
        Expression changed = change switch
        {
            "stores the field" => Assign(Access(This(g.Car), g.Spare, 37), New(g.F.Engine)),
            "replaces the field" => new ReplaceExpression(HandBuiltModel.Node(), Access(This(g.Car), g.Spare, 37), New(g.F.Engine), g.F.Engine),
            "takes the field" => new ReplaceExpression(HandBuiltModel.Node(), Access(This(g.Car), g.Spare, 37), New(g.F.Engine), g.F.Engine, isTake: true),
            "swaps the field" => new SwapExpression(HandBuiltModel.Node(), Access(This(g.Car), g.Spare, 37), Ref(e), g.F.Engine),
            "calls a member that writes it" => CallOn(This(g.Car), g.Direct, 37),
            "calls that member bare" => new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(), g.Direct), [], g.F.Void, g.Direct, []),
            "calls a member whose setter writes it" => CallOn(This(g.Car), g.SetsThroughProperty, 37),
            "sets a property that writes it" => Set(at, g.SetsSpare),
            "lends the holder borrowed" => Pass(g.Lend, at),
            "passes the holder to a borrowed constructor parameter" => g.Build(at),
            _ => Pass(g.Give, at),
        };
        var tier = change == "moves the holder" ? ThisTier.Owned : ThisTier.Borrowed;
        var member = g.F.Body(g.Car, "M", tier, Declare(e, New(g.F.Engine)), Declare(s, Into(s, Access(This(g.Car), g.Spare))), Run(changed), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = Leases(g.Diagnose(member.Body!, member), change);
        Assert.Equal(refusal, Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("stores the field", "MIST0229")]
    [InlineData("swaps the field", "MIST0229")]
    [InlineData("calls a member that writes it", "MIST0235")]
    [InlineData("sets a property that writes it", "MIST0235")]
    [InlineData("lends the holder borrowed", "MIST0234")]
    [InlineData("passes the holder to a borrowed constructor parameter", "MIST0234")]
    public void WhileAFieldLeaseOfABorrowedHolderIsLiveNothingReplacesTheField(string change, string refusal)
    {
        var c = Bound(Tiered("c", g.Car, OwnershipKind.Borrowed));
        var at = Ref(c, 37);
        var s = Local("s", g.F.Engine, infers: true);
        var e = Local("e", g.F.Engine, OwnershipKind.Owned);
        Expression changed = change switch
        {
            "stores the field" => Assign(Access(Ref(c), g.Spare, 37), New(g.F.Engine)),
            "swaps the field" => new SwapExpression(HandBuiltModel.Node(), Access(Ref(c), g.Spare, 37), Ref(e), g.F.Engine),
            "calls a member that writes it" => CallOn(Ref(c), g.Direct, 37),
            "sets a property that writes it" => Set(at, g.SetsSpare),
            "lends the holder borrowed" => Pass(g.Lend, at),
            _ => g.Build(at),
        };
        var body = HandBuiltModel.Block(Declare(e, New(g.F.Engine)), Declare(s, Into(s, Access(Ref(c), g.Spare))), Run(changed), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = Leases(g.Diagnose(body, null), change);
        Assert.Equal(refusal, Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ASetterThatOnlyReadsALeasedFieldIsNoWriteOfIt()
    {
        var s = Local("s", g.F.Engine, infers: true);
        var member = g.F.Body(g.Car, "M", null, Declare(s, Into(s, Access(This(g.Car), g.Spare))), Run(Set(This(g.Car), g.CountsSpare)), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData("an inferred lease")]
    [InlineData("a declared borrowed lease")]
    public void WhileAFieldLeaseOfAnOwnedLocalIsLiveItsHolderIsLentMutablyNowhereAndRefusedOnce(string lease)
    {
        var d = Local("d", g.Car, OwnershipKind.Owned);
        var s = lease == "an inferred lease" ? Local("s", g.F.Engine, infers: true) : Local("s", g.F.Engine, OwnershipKind.Borrowed);
        Expression value = lease == "an inferred lease" ? Into(s, Access(Ref(d), g.Spare)) : Access(Ref(d), g.Spare);
        var member = g.F.Body(g.Car, "M", null, Declare(d, New(g.Car)), Declare(s, value), Run(Pass(g.Lend, Ref(d, 37))), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal("MIST0234", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ABareRefLendOfAHolderWhoseFieldIsLeasedIsRefusedAsAMutableLendAndAsABareRef()
    {
        var pass = Static("Pass", g.F.Void, Tiered("c", g.Car, OwnershipKind.Unrestricted, isRef: true));
        var d = Local("d", g.Car, OwnershipKind.Owned);
        var s = Local("s", g.F.Engine, infers: true);
        var member = g.F.Body(g.Car, "M", null, Declare(d, New(g.Car)), Declare(s, Into(s, Access(Ref(d), g.Spare))), Run(Pass(pass, Ref(d, 37))), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal(["MIST0234", "MIST0509"], found.Select(diagnostic => diagnostic.Number.Value).Order());
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("stores the ancestor", "MIST0234")]
    [InlineData("calls a member that writes the field", "MIST0235")]
    public void WhileALeaseOfANestedFieldIsLiveItsAncestorSlotStaysPut(string change, string refusal)
    {
        var s = Local("s", g.F.Engine, infers: true);
        Expression changed = change == "stores the ancestor" ? Assign(Access(This(g.Car), g.In, 37), New(g.Inner)) : CallOn(This(g.Car), g.Deep, 37);
        var member = g.F.Body(g.Car, "M", null, Declare(s, Into(s, Access(Access(This(g.Car), g.In), g.Nested))), Run(changed), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal(refusal, Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void WhileAFieldLeaseOfTheExtensionReceiverIsLiveTheFieldIsNotStored()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = g.Car, Receiver = new LocalVariable("self", g.Car) { IsReceiver = true } };
        var s = Local("s", g.F.Engine, infers: true);
        var member = new Method("M", g.F.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(
                Declare(s, Into(s, Access(Ref(block.Receiver!), g.Spare))), Run(Assign(Access(Ref(block.Receiver!), g.Spare, 37), New(g.F.Engine))), Run(Pass(g.Look, Ref(s)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);
        using var entered = g.Entered(block);

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal("MIST0229", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void AStoreThroughACopyOfThisWhoseLendingMetTheFieldLeaseIsRefusedAtTheCopyAndAtTheStore()
    {
        var s = Local("s", g.F.Engine, infers: true);
        var me = Local("me", g.Car, infers: true);
        var member = g.F.Body(
            g.Car, "M", ThisTier.Borrowed, Declare(s, Into(s, Access(This(g.Car), g.Spare))), Declare(me, new ThisExpression(HandBuiltModel.Node(37), g.Car)),
            Run(Assign(Access(Ref(me), g.Spare), New(g.F.Engine))), Run(Pass(g.Look, Ref(s))));
        using var entered = g.Entered();

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal(["MIST0234", "MIST0229"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    private static List<Diagnostic> Leases(IEnumerable<Diagnostic> found, string change)
    {
        return [.. found.Where(diagnostic => change != "swaps the field" || diagnostic.Number.Value != "MIST0264")];
    }
}