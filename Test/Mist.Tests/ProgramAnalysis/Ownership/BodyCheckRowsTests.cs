using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class BodyCheckRowsTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly Method look;
    private readonly Method sink;

    public BodyCheckRowsTests()
    {
        u = n.U;
        look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine));
        sink = n.Static("Sink", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("owned", u.F.Engine));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WritingACopyableOwnedStructFieldRequiresABorrowOfThis(bool qualified)
    {
        var plain = OwnedStruct("Plain");
        var field = OwnedSlotFragments.Hold(plain, "V", u.F.Int32);
        Expression slot = qualified ? OwnedSlotFragments.Access(new ThisExpression(Node(), plain), field)
            : new FieldReferenceExpression(Node(), field);
        var body = Block(NestedFragments.Run(OwnedSlotFragments.Assign(slot, Literal(field.Type, 310L))));
        var bump = new Method("Bump", field.Type, [], default) { DeclaringType = plain };

        var findings = Check(new CheckedBody(bump, [body], Holder.Borrowed) { Body = body });

        Assert.Empty(findings.Uses);
        Assert.Equal(ThisTier.Borrowed, findings.Proved.Level);
    }

    [Fact]
    public void ALocalDeclaredFromAParameterIsInferredFromTheUsesTheRowsMake()
    {
        var g = LendFragments.Parameter("g", u.F.Engine, LendFragments.Tier("owned"));
        var y = new LocalVariable("y", u.F.Engine);
        var body = Block(
            LendFragments.Declare(y, UsesFragments.Ref(g)),
            NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(g))),
            NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(y))));

        var findings = Check(new CheckedBody(look, [body], Holder.Borrowed) { Body = body, Parameters = [g] });

        Assert.Equal(Holder.Frozen, findings.Annotation.Tiers[y]);
        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Rows);
    }

    [Fact]
    public void TheAnnotationSaysOfAMarkedPositionThatACloneIsCalledUnderTheTierInferredForItsSource()
    {
        var lease = LendFragments.Parameter("lease", u.F.Engine, LendFragments.Tier("frozen"));
        var y = new LocalVariable("y", u.F.Engine);
        var marked = new CloneExpression(Node(), UsesFragments.Ref(y));
        var body = Block(LendFragments.Declare(y, UsesFragments.Ref(lease)), NestedFragments.Run(UsesFragments.Call(sink, null, marked)));

        var findings = Check(new CheckedBody(sink, [body], Holder.Borrowed) { Body = body, Parameters = [lease] });

        Assert.Equal(Holder.Frozen, findings.Annotation.Tiers[y]);
        Assert.True(findings.Annotation.Clones[marked]);
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void TheAnnotationSaysNoCloneIsCalledWhereTheSourceIsOwnedAndLeavesOutAMarkedPositionOfANestedBody()
    {
        var y = new LocalVariable("y", u.F.Engine);
        var marked = new CloneExpression(Node(), UsesFragments.Ref(y));
        var nested = new CloneExpression(Node(), UsesFragments.Ref(y));
        var body = Block(
            LendFragments.Declare(y, UsesFragments.New(u.F.Engine, null, [])),
            NestedFragments.Run(n.Lambda(MemberSignature.Nothing, nested)),
            NestedFragments.Run(UsesFragments.Call(sink, null, marked)));

        var findings = Check(new CheckedBody(sink, [body], Holder.Borrowed) { Body = body });

        Assert.Equal(Holder.Owner, findings.Annotation.Tiers[y]);
        Assert.False(findings.Annotation.Clones[marked]);
        Assert.DoesNotContain(nested, findings.Annotation.Clones.Keys);
        Assert.Empty(findings.Uses);
    }

    [Fact]
    public void AnInitializersValueIsAMoveIntoItsFieldSoAFieldOfThisIsRefusedAndAnOrdinaryFieldSharesIt()
    {
        var held = OwnedSlotFragments.Access(new ThisExpression(Node(), u.Gauge), u.Inner);
        var fresh = UsesFragments.New(u.F.Engine, null, []);
        var shared = UsesFragments.New(u.F.Engine, null, []);

        var spare = u.Property(u.Gauge, "Spare", u.F.Engine, ThisTier.ReadonlyRef);
        var read = OwnedSlotFragments.Access(new ThisExpression(Node(), u.Gauge), u.Inner);

        var moved = Check(new CheckedBody(u.Inner, [held], Holder.Borrowed) { Initializes = u.Inner });
        var stored = Check(new CheckedBody(spare, [read], Holder.Borrowed) { Initializes = spare });
        var made = Check(new CheckedBody(u.Inner, [fresh], Holder.Borrowed) { Initializes = u.Inner });
        var kept = Check(new CheckedBody(u.Seen, [shared], Holder.Borrowed) { Initializes = u.Seen });
        var refused = Assert.Single(moved.Uses).Refusal;

        Assert.Equal((held, UseAction.Move, Holder.Borrowed), (refused.Use.At, refused.Use.Action, refused.Holder));
        Assert.Equal((read, UseAction.Move), (Assert.Single(stored.Uses).Refusal.Use.At, stored.Uses[0].Refusal.Use.Action));
        Assert.Empty(made.Uses);
        Assert.Empty(made.Rows);
        Assert.Equal((RowReason.Shared, shared, u.Seen), (Assert.Single(kept.Rows).Refusal.Reason, kept.Rows[0].Refusal.At, kept.Rows[0].Refusal.Subject));
    }

    [Fact]
    public void AChainCallMovesItsArgumentBeforeTheBlockRuns()
    {
        var p = LendFragments.Parameter("p", u.F.Engine, LendFragments.Tier("owned"));
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var target = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking("owned", open)], default) { DeclaringType = u.Gauge };
        var passed = UsesFragments.Ref(p);
        var after = UsesFragments.Ref(p);
        var block = Block(NestedFragments.Run(UsesFragments.Call(look, null, after)));
        var chaining = new Constructor("Gauge", u.Gauge, [p.Parameter!], default)
        {
            DeclaringType = u.Gauge,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = target,
            ChainParameterTypes = [u.F.Engine],
        };
        chaining.ChainArgumentsList.Add(passed);

        var findings = Check(new CheckedBody(chaining, [passed, block], Holder.Borrowed) { Body = block, Parameters = [p] });
        var refused = Assert.Single(findings.Uses).Refusal;

        Assert.Equal((after, new Place(p), passed), (refused.Use.At, refused.Moved, refused.MovedAt));
        Assert.Empty(findings.Rows);
    }

    [Theory]
    [InlineData("owned", false, "tmp:Move tmp:End")]
    [InlineData("frozen", false, "tmp:Freeze tmp:End")]
    [InlineData("frozen", true, "spare:Freeze tmp:Freeze tmp:End")]
    public void ATemporaryAChainArgumentMayBeIsEndedByTheChainCallOnceItHasReturnedAndNotByTheArgumentsRoot(string tier, bool coalesced, string expected)
    {
        var spare = LendFragments.Parameter("spare", u.F.Engine, LendFragments.Tier("owned"));
        var made = UsesFragments.New(u.F.Engine, null, []);
        Expression passed = coalesced ? new CoalesceExpression(Node(), UsesFragments.Ref(spare), made, u.F.Engine) : made;
        var block = Block();
        var chaining = new Constructor("Gauge", u.Gauge, [spare.Parameter!], default)
        {
            DeclaringType = u.Gauge,
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking(tier, u.F.Engine)], default) { DeclaringType = u.Gauge },
            ChainParameterTypes = [u.F.Engine],
        };
        chaining.ChainArgumentsList.Add(passed);
        var view = n.View(passed, block) with { Body = block, Parameters = [spare] };

        Assert.Empty(UsesFragments.Uses(UsesTable.Of(new FlowStep(FlowStepKind.End, passed), view)));
        Assert.Equal(expected, string.Join(' ', UsesFragments.Uses(UsesTable.Chained(chaining, view))));
    }

    [Fact]
    public void TheLevelABodyNeedsIsWhatItsWriteOfAFieldAsksWhateverLevelTheRunTried()
    {
        var target = OwnedSlotFragments.Access(new ThisExpression(Node(), u.Gauge), u.V);
        var body = Block(NestedFragments.Run(StoreFragments.Assign(target, Literal(u.F.Int32, 1L))));

        var findings = Check(new CheckedBody(look, [body], Holder.ReadonlyRef) { Body = body });

        Assert.Equal(ThisTier.Borrowed, findings.Proved.Level);
        Assert.Equal((target, UseAction.Write), (Assert.Single(findings.Uses).Refusal.Use.At, findings.Uses[0].Refusal.Use.Action));
    }

    [Fact]
    public void AnAsyncBlocksBodyNeedsWhatItsCallsTakeOfAnEnclosingLocal()
    {
        var g = LendFragments.Parameter("g", u.F.Engine, LendFragments.Tier("frozen"));
        var body = Block(
            NestedFragments.Run(UsesFragments.Call(look, null, UsesFragments.Ref(g))),
            NestedFragments.Run(UsesFragments.Call(sink, null, UsesFragments.Ref(g))));

        var findings = Check(new CheckedBody(n.Spawn(), [body], Holder.Borrowed) { Body = body, Nesting = Nesting.Task });

        Assert.Empty(findings.Uses);
        Assert.Equal<Need>(
            [new Need(new Place(g), Holder.Frozen, AsLeaseArgument: true), new Need(new Place(g), Holder.Owner, AsLeaseArgument: false)],
            findings.Proved.Needs);
    }

    [Fact]
    public void AScopeOverALeaseIsRaisedWhereACallUnderItReadsTheInstalledValueAtBorrowed()
    {
        var lease = LendFragments.Parameter("lease", n.Conn, LendFragments.Tier("borrowed"));
        var c = new LocalVariable("c", n.Conn) { IsContextBound = true };
        var bump = n.Static("Bump", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Borrowed));
        var body = Block(NestedFragments.With(UsesFragments.Ref(lease), c, NestedFragments.Run(UsesFragments.Call(bump, null))));

        var findings = Check(new CheckedBody(bump, [body], Holder.Borrowed) { Body = body, Parameters = [lease] });

        Assert.Equal(Holder.Borrowed, findings.Annotation.Tiers[c]);
        Assert.Empty(findings.Uses);
        Assert.Empty(findings.Rows);
    }

    private BodyFindings Check(CheckedBody body)
    {
        var view = n.View([.. body.Roots]);

        return BodyCheck.Check(new FlowGraphs(), body, view.Signatures, view.Clones);
    }
}