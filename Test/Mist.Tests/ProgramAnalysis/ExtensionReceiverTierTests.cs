using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// In a member of an extension block over an owned value type the block's receiver is held at the member's this-tier,
/// written or inferred from the body's uses of the receiver as owned-fields Requirement 17 infers it for <c>this</c>, and
/// a call of the member lends or takes its receiver at that tier as a call of an instance member does.
/// </summary>
[Trait("Tier", "2")]
public sealed class ExtensionReceiverTierTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly Method read;
    private readonly Method freeze;

    public ExtensionReceiverTierTests()
    {
        read = Static("Read", f.Void, Tiered("e", OwnershipKind.Unrestricted, isRef: true));
        freeze = Static("Freeze", f.Void, Tiered("e", OwnershipKind.Frozen));
    }

    [Theory]
    [InlineData("reads a copy", ThisTier.ReadonlyRef)]
    [InlineData("freezes a copy", ThisTier.Frozen)]
    [InlineData("changes a copy", ThisTier.Borrowed)]
    [InlineData("changes the receiver", ThisTier.Borrowed)]
    public void TheReceiverIsHeldAtTheTierTheSameBodyGivesThis(string body, ThisTier tier)
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", null, Statements(body, Ref(block.Receiver!)));
        var twin = f.Body(f.Engine, "M", null, Statements(body, This(f.Engine)));
        FlowGraphs.Shared.Register(member.Body!, member);

        Assert.Equal(ThisTiers.Source(twin, null, new ThisTiers()), ThisTiers.Source(member, null, new ThisTiers()));
        Assert.Equal(tier, ThisTiers.Source(member, null, new ThisTiers()));
        Assert.Equal(tier, LocalOwnership.For(member.Body!).Of(block.Receiver!));
        Assert.Empty(Diagnose(member.Body!, member));
    }

    [Fact]
    public void AnAliasOfTheReceiverChangedUnderAFrozenClauseIsRefused()
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", ThisTier.Frozen, Statements("changes a copy", Ref(block.Receiver!)));
        FlowGraphs.Shared.Register(member.Body!, member);

        Assert.Contains(Diagnose(member.Body!, member), diagnostic => diagnostic.Number.Value == "MIST0232");
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Frozen, "MIST0231")]
    [InlineData(ThisTier.Frozen, OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData(ThisTier.Owned, OwnershipKind.Borrowed, "MIST0231")]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Borrowed, null)]
    [InlineData(ThisTier.Frozen, OwnershipKind.Frozen, null)]
    public void ACallLendsTheReceiverAtTheMembersTier(ThisTier tier, OwnershipKind given, string? refused)
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", tier);
        var receiver = Bound(Tiered("e", given, isRef: given == OwnershipKind.Unrestricted));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(receiver), member)));

        var found = f.Model.Analyze(new TierAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(refused is null ? [] : [refused], found);
    }

    [Fact]
    public void ACallOfAnOwnedMemberConsumesItsReceiver()
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", ThisTier.Owned);
        var e = Local("e", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(CallOn(Ref(e), member)), Run(CallOn(Ref(e, 37), f.Rev, 37)));

        var found = Assert.Single(Diagnose(body, null));
        Assert.Equal("MIST0227", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void AnOwnedStructReceiverThatNeedsBorrowedKeepsItsUntieredReading()
    {
        var block = Block(f.Margin);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var member = Member(block, "Tune", null, Run(CallOn(Access(Ref(block.Receiver!), edge), f.Rev)));
        var tiers = new ThisTiers();

        Assert.Null(tiers.Receiver(member));
        Assert.Equal(ThisTier.None, tiers.Inferred(member));
    }

    [Fact]
    public void AnOwnedStructReceiverThatOnlyReadsIsHeldAtReadonlyRef()
    {
        var block = Block(f.Margin);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var member = Member(block, "Look", null, Run(Pass(read, Access(Ref(block.Receiver!), edge))));

        Assert.Same(block.Receiver, new ThisTiers().Receiver(member));
        Assert.Equal(ThisTier.ReadonlyRef, ThisTiers.Source(member, null, new ThisTiers()));
    }

    [Fact]
    public void AGenericOrUnknownReceiverIsNotHeldAtATier()
    {
        var block = Block(DeclarationFragments.Parameter(f.Engine, f.Engine.Scope, "T"));
        var generic = Member(block, "G", null, Run(CallOn(Ref(block.Receiver!), f.Rev)));
        var unknown = Member(Block(UnknownType.Instance), "U", null);

        Assert.Null(new ThisTiers().Receiver(generic));
        Assert.Null(new ThisTiers().Receiver(unknown));
    }

    private Statement[] Statements(string body, Expression self)
    {
        var me = Local("me", f.Engine, infers: true);
        return body switch
        {
            "reads a copy" => [Declare(me, self), Run(Pass(read, Ref(me)))],
            "freezes a copy" => [Declare(me, self), Run(Pass(freeze, Ref(me)))],
            "changes a copy" => [Declare(me, self), Run(CallOn(Ref(me), f.Rev))],
            _ => [Run(CallOn(self, f.Rev))],
        };
    }

    private static ExtensionBlock Block(IMistType receiver)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = receiver, Receiver = new LocalVariable("self", receiver) };
    }

    private Method Member(ExtensionBlock block, string name, ThisTier? tier, params Statement[] statements)
    {
        var method = new Method(name, f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = tier,
            Body = HandBuiltModel.Block(statements),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(method);
        return method;
    }

    private IReadOnlyList<Diagnostic> Diagnose(Block body, Method? member)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. f.Model.Analyze(new TierAnalyzer(), body, member: member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, member: member)];
    }

    private Parameter Tiered(string name, OwnershipKind ownership, bool isRef = false)
    {
        return new Parameter(name, f.Engine, new ParameterModifier(isRef, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}