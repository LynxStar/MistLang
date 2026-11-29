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
        using var entered = Entered(block);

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
        using var entered = Entered(block);

        var refusal = Assert.Single(Diagnose(member.Body!, member), diagnostic => diagnostic.Number.Value == "MIST0232");
        Assert.Contains("access to 'self'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SubstructuralDiscipline.Linear)]
    [InlineData(SubstructuralDiscipline.None)]
    public void AnOwnedMemberMovesItsReceiverOnceAsAMemberOfTheTypeMovesThis(SubstructuralDiscipline discipline)
    {
        var type = discipline == SubstructuralDiscipline.Linear ? f.Ticket : f.Engine;
        var block = Block(type);
        var take = Static("Take", f.Void, new Parameter("t", type, new ParameterModifier(false, false, OwnershipKind.Owned))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
        });
        var twice = Member(block, "Twice", ThisTier.Owned, Run(Pass(take, Ref(block.Receiver!))), Run(Pass(take, Ref(block.Receiver!, 37))));
        var once = Member(block, "Once", ThisTier.Owned, Run(Pass(take, Ref(block.Receiver!))));
        using var entered = Entered(block);

        var found = Assert.Single(Diagnose(twice.Body!, twice));

        Assert.Equal("MIST0227", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
        Assert.Empty(Diagnose(once.Body!, once));
    }

    [Fact]
    public void AnOwnedMemberMovesAClonableReceiverInsteadOfCloningIt()
    {
        var block = Block(f.Engine);
        var take = Static("Take", f.Void, new Parameter("t", f.Engine, new ParameterModifier(false, false, OwnershipKind.Owned)));
        var twice = Member(block, "Twice", ThisTier.Owned, Run(Pass(take, Pending(Ref(block.Receiver!)))), Run(Pass(take, Pending(Ref(block.Receiver!, 37)))));
        var lent = Member(block, "Lent", ThisTier.Borrowed, Run(Pass(take, Pending(Ref(block.Receiver!)))), Run(Pass(take, Pending(Ref(block.Receiver!)))));
        using var entered = Entered(block);

        var found = Assert.Single(Diagnose(twice.Body!, twice));
        Assert.Equal("MIST0227", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
        Assert.DoesNotContain(Diagnose(lent.Body!, lent), diagnostic => diagnostic.Number.Value == "MIST0227");
    }

    [Fact]
    public void ABareCallOfAMemberOfTheSameBlockIsACallOnTheReceiver()
    {
        var block = Block(f.Ticket);
        var take = Static("Take", f.Void, new Parameter("t", f.Ticket, new ParameterModifier(false, false, OwnershipKind.Owned)));
        var once = Member(block, "Once", ThisTier.Owned, Run(Pass(take, Ref(block.Receiver!))));
        var bare = new InvocationExpression(HandBuiltModel.Node(37), new MethodReferenceExpression(HandBuiltModel.Node(37), once), [], f.Void, once, []);
        var twice = Member(block, "Twice", ThisTier.Owned, Run(Call(once)), Run(bare));
        using var entered = Entered(block);

        var found = Assert.Single(Diagnose(twice.Body!, twice));
        Assert.Equal("MIST0227", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Theory]
    [InlineData(ThisTier.Owned, "Owned")]
    [InlineData(ThisTier.Frozen, "Frozen")]
    public void TheReceiverIsARootAtTheMembersTier(ThisTier tier, string expected)
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", tier, Run(Pass(freeze, Ref(block.Receiver!))));
        using var entered = Entered(block);

        Assert.Equal(Enum.Parse<RootTier>(expected), RootTiers.Of(block.Receiver!, LocalOwnership.For(member.Body!), new ThisTiers()));
    }

    [Fact]
    public void ABorrowedMemberStillCannotHandItsReceiverOnAsAnOwnedValue()
    {
        var block = Block(f.Engine);
        var take = Static("Take", f.Void, new Parameter("t", f.Engine, new ParameterModifier(false, false, OwnershipKind.Owned))
        {
            DeclarationNode = DeclarationFragments.At<ParameterNode>(37),
        });
        var member = Member(block, "M", ThisTier.Borrowed, Run(Pass(take, Ref(block.Receiver!))));
        using var entered = Entered(block);

        Assert.Contains(Diagnose(member.Body!, member), diagnostic => diagnostic.Number.Value == "MIST0264" && diagnostic.Message.Contains("'self' is the receiver", StringComparison.Ordinal));
    }

    [Fact]
    public void AFieldLentThroughTheReceiverIsJudgedAtTheMembersTier()
    {
        var block = Block(f.Rig);
        var member = Member(block, "M", ThisTier.ReadonlyRef, Run(Pass(freeze, Access(Ref(block.Receiver!), f.First))));
        var twin = new Method("M", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = f.Rig,
            DeclaredThisTier = ThisTier.ReadonlyRef,
            Body = HandBuiltModel.Block(Run(Pass(freeze, Access(This(f.Rig), f.First)))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Rig.MethodsList.Add(twin);
        using var entered = Entered(block, f.Rig);

        var found = Diagnose(member.Body!, member).Select(diagnostic => diagnostic.Number.Value).Order();

        Assert.Equal(["MIST0230", "MIST0232"], found);
        Assert.Equal(found, Diagnose(twin.Body!, twin).Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Theory]
    [InlineData("reads", null)]
    [InlineData("changes the receiver", "MIST0231 MIST0571")]
    public void AGetterHoldsTheReceiverAtReadonlyRefAsAnInstanceGetterHoldsThis(string body, string? refused)
    {
        var block = Block(f.Engine);
        var getter = Getter(body, Ref(block.Receiver!));
        var property = new Property("P", f.Int32, DeclarationFragments.Public) { DeclaringBlock = block, Getter = getter };
        block.PropertiesList.Add(property);
        var twinGetter = Getter(body, This(f.Engine));
        var twin = new Property("P", f.Int32, DeclarationFragments.Public) { DeclaringType = f.Engine, Getter = twinGetter };
        f.Engine.PropertiesList.Add(twin);
        using var entered = Entered(block, f.Engine);

        var found = Diagnose(getter.Body!, property).Select(diagnostic => diagnostic.Number.Value).Order();

        Assert.Equal(ThisTier.ReadonlyRef, LocalOwnership.For(getter.Body!).Of(block.Receiver!));
        Assert.Equal(refused is null ? [] : refused.Split(' '), found);
        Assert.Equal(found, Diagnose(twinGetter.Body!, twin).Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Frozen, "MIST0231")]
    [InlineData(ThisTier.Frozen, OwnershipKind.Unrestricted, "MIST0231")]
    [InlineData(ThisTier.Owned, OwnershipKind.Borrowed, "MIST0231")]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Borrowed, null)]
    [InlineData(ThisTier.Frozen, OwnershipKind.Frozen, null)]
    [InlineData(ThisTier.ReadonlyRef, OwnershipKind.Frozen, null)]
    [InlineData(ThisTier.ReadonlyRef, OwnershipKind.Borrowed, null)]
    public void ACallLendsTheReceiverAtTheMembersTier(ThisTier tier, OwnershipKind given, string? refused)
    {
        var block = Block(f.Engine);
        var member = Member(block, "M", tier);
        var receiver = Bound(Tiered("e", given, isRef: given == OwnershipKind.Unrestricted));
        var body = HandBuiltModel.Block(Run(CallOn(Ref(receiver), member)));

        var found = f.Model.Analyze(new TierAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value);

        Assert.Equal(refused is null ? [] : [refused], found);
    }

    [Theory]
    [InlineData(ThisTier.Borrowed, OwnershipKind.Frozen)]
    [InlineData(ThisTier.ReadonlyRef, OwnershipKind.Borrowed)]
    public void ACallConflictsWithAnOutstandingLeaseAsAnInstanceCallDoes(ThisTier tier, OwnershipKind lease)
    {
        var member = Member(Block(f.Engine), "M", tier);
        var twin = f.Method(f.Engine, "M", tier);

        Assert.Equal(["MIST0229"], Conflict(member, lease));
        Assert.Equal(["MIST0229"], Conflict(twin, lease));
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
    public void AnOwnedStructReceiverThatNeedsBorrowedIsHeldAtBorrowedAsTheCallersLocation()
    {
        var block = Block(f.Margin);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var member = Member(block, "Tune", null, Run(CallOn(Access(Ref(block.Receiver!), edge), f.Rev)));
        var tiers = new ThisTiers();

        Assert.Same(block.Receiver, ThisTiers.ExtensionReceiver(member));
        Assert.Equal(ThisTier.Borrowed, tiers.Inferred(member));
        Assert.True(StructReceivers.ByLocation(member, tiers));
    }

    [Fact]
    public void AnOwnedStructReceiverThatOnlyReadsIsHeldAtReadonlyRef()
    {
        var block = Block(f.Margin);
        var edge = f.Margin.FieldsList.Single(field => field.Name == "Edge");
        var member = Member(block, "Look", null, Run(Pass(read, Access(Ref(block.Receiver!), edge))));

        Assert.Same(block.Receiver, ThisTiers.ExtensionReceiver(member));
        Assert.Equal(ThisTier.ReadonlyRef, ThisTiers.Source(member, null, new ThisTiers()));
    }

    [Fact]
    public void AGenericReceiverIsNotHeldAtATierAndItsCallIsNoHandOut()
    {
        var block = Block(DeclarationFragments.Parameter(f.Engine, f.Engine.Scope, "T"));
        var generic = Member(block, "G", null, Run(CallOn(Ref(block.Receiver!), f.Rev)));

        Assert.Null(ThisTiers.ExtensionReceiver(generic));
        Assert.Empty(CallSide(generic));
    }

    [Fact]
    public void AnUnknownReceiverIsNotHeldAtATierAndItsCallHandsTheValueOut()
    {
        var unknown = Member(Block(UnknownType.Instance), "U", null);

        Assert.Null(ThisTiers.ExtensionReceiver(unknown));
        Assert.Equal(["MIST0486"], CallSide(unknown));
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

    private IEnumerable<string> Conflict(Method member, OwnershipKind lease)
    {
        var e = Local("e", f.Engine, infers: true);
        var held = new LocalVariable("held", f.Engine) { Ownership = lease };
        Statement use = lease == OwnershipKind.Frozen ? Run(Pass(freeze, Ref(held))) : Run(CallOn(Ref(held), f.Rev));
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Declare(held, Ref(e)), Run(CallOn(Ref(e), member)), use);

        return f.Model.Analyze(new OwnershipAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value);
    }

    private IEnumerable<string> CallSide(Method member)
    {
        var e = Local("e", f.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(CallOn(Ref(e), member)));

        return [.. Diagnose(body, null).Select(diagnostic => diagnostic.Number.Value), .. f.Model.Analyze(new HandOutAnalyzer(), body).Select(diagnostic => diagnostic.Number.Value)];
    }

    private PropertyAccessor Getter(string body, Expression self)
    {
        Statement first = body == "reads" ? Run(Pass(read, self)) : Run(CallOn(self, f.Rev));
        return new PropertyAccessor { Body = HandBuiltModel.Block(first, new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) };
    }

    private IDisposable Entered(ExtensionBlock block, params DeclaredType[] types)
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Extensions.Add(block);
        unit.Types.AddRange(types);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        return FlowGraphs.Enter(f.Model.Model);
    }

    private static ExtensionBlock Block(IMistType receiver)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = receiver, Receiver = new LocalVariable("self", receiver) { IsReceiver = true } };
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

    private IReadOnlyList<Diagnostic> Diagnose(Block body, object? member)
    {
        return [.. f.Model.Analyze(new OwnershipAnalyzer(), body, member: member), .. f.Model.Analyze(new TierAnalyzer(), body, member: member),
            .. f.Model.Analyze(new TierInferenceAnalyzer(), body, member: member)];
    }

    private Parameter Tiered(string name, OwnershipKind ownership, bool isRef = false)
    {
        return new Parameter(name, f.Engine, new ParameterModifier(isRef, isRef, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }

    private static CloneExpression Pending(Expression source)
    {
        return new CloneExpression(source.Node, source) { PendingSelf = true };
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}