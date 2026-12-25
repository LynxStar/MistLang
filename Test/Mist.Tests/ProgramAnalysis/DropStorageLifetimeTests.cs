using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DropStorageLifetimeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, "handoff", false)]
    [InlineData(true, "handoff", false)]
    [InlineData(false, "replace", true)]
    [InlineData(true, "replace", true)]
    [InlineData(false, "branch", true)]
    [InlineData(true, "branch", true)]
    [InlineData(false, "return", false)]
    [InlineData(true, "return", false)]
    [InlineData(false, "repeat", true)]
    [InlineData(true, "repeat", true)]
    [InlineData(false, "propagate", true)]
    [InlineData(true, "propagate", true)]
    [InlineData(false, "drop", true)]
    [InlineData(true, "drop", true)]
    public void ARelevantSlotsReleaseFollowsHandoffsAndSuccessfulStores(bool property, string path, bool owes)
    {
        var (slot, read) = Slot(property);
        var take = new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true });
        var passed = read();
        var handoff = Run(f.Call(take, passed));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), f.New(7, f.Shared), f.Shared);
        var passedAgain = read();
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var body = path switch
        {
            "replace" => HandBuiltModel.Block(handoff, Run(write)),
            "branch" => HandBuiltModel.Block(handoff, f.If(HandBuiltModel.Block(Run(write)))),
            "return" => HandBuiltModel.Block(handoff, new ReturnStatement(null, f.Void), Run(write)),
            "repeat" => HandBuiltModel.Block(handoff, Run(write), Run(f.Call(take, passedAgain))),
            "propagate" => HandBuiltModel.Block(handoff, Run(write), Run(result.Propagate(f.Call(attempt), attempt.ReturnType))),
            "drop" => HandBuiltModel.Block(Run(DropOf(read()))),
            _ => HandBuiltModel.Block(handoff),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.True(plan.Covers(slot));
        Assert.Equal(owes, plan.ReleaseOf(slot) != LifetimeRelease.None);
        if(path != "drop")
        {
            Assert.False(plan.Replaces(write, out _));
        }

        if(path is "replace" or "branch" or "propagate" or "repeat")
        {
            Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(slot));
            Assert.Contains(plan.MarksAfter(passed), mark => ReferenceEquals(mark.Owner, slot) && !mark.Owned);
            Assert.Contains(plan.MarksAfter(write), mark => ReferenceEquals(mark.Owner, slot) && mark.Owned);
        }

        if(path == "repeat")
        {
            Assert.Contains(plan.MarksAfter(passedAgain), mark => ReferenceEquals(mark.Owner, slot) && !mark.Owned);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThrowBeforeTheHandoffStillOwesTheHeldSlot(bool property)
    {
        var (slot, read) = Slot(property);
        var take = new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Run(f.Call(take, read())));
        var drop = f.HolderDrop(body);

        Assert.Equal(LifetimeRelease.Guarded, LocalLifetimes.Plan(body, drop, f.Holder).ReleaseOf(slot));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExchangeStoreRenewsAHandedOnFieldOnThePathItRuns(bool conditional)
    {
        var (slot, read) = Slot(property: false);
        var passed = read();
        var replace = new ReplaceExpression(HandBuiltModel.Node(), read(), f.New(7, f.Shared), f.Shared);
        Statement store = conditional ? f.If(HandBuiltModel.Block(Run(replace))) : Run(replace);
        var body = HandBuiltModel.Block(Run(f.Call(TakeShared(), passed)), store);
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(slot));
        Assert.Contains(plan.MarksAfter(passed), mark => ReferenceEquals(mark.Owner, slot) && !mark.Owned);
        Assert.Contains(plan.MarksAfter(replace), mark => ReferenceEquals(mark.Owner, slot) && mark.Owned);
        Assert.DoesNotContain(plan.MarksAfter(replace.Value), mark => ReferenceEquals(mark.Owner, slot));
    }

    [Fact]
    public void ATakeStoresNothingInAHandedOnField()
    {
        var (slot, read) = Slot(property: false);
        var take = new ReplaceExpression(HandBuiltModel.Node(), read(), f.New(0, f.Shared), f.Shared, isTake: true);
        var body = HandBuiltModel.Block(Run(f.Call(TakeShared(), read())), Declare(f.Local("taken", f.Shared), take));
        var drop = f.HolderDrop(body);

        Assert.Equal(LifetimeRelease.None, LocalLifetimes.Plan(body, drop, f.Holder).ReleaseOf(slot));
    }

    [Theory]
    [InlineData("none", null, null)]
    [InlineData("always", "Owned", "Unowned")]
    [InlineData("branch", "Owned", "Owned, Unowned")]
    public void ASwapExchangesWhatEachFieldOwes(string handoff, string? left, string? right)
    {
        var (slot, read) = Slot(property: false);
        var other = new Field("Other", f.Shared, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(other);
        var swap = new SwapExpression(HandBuiltModel.Node(), read(), Ref(other), f.Void);
        var passes = Run(f.Call(TakeShared(), read()));
        var body = handoff switch
        {
            "always" => HandBuiltModel.Block(passes, Run(swap)),
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passes)), Run(swap)),
            _ => HandBuiltModel.Block(Run(swap)),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.Equal(left, plan.SwappedAt(swap).Where(side => ReferenceEquals(side.Owner, slot)).Select(side => side.Holding.ToString()).SingleOrDefault());
        Assert.Equal(right, plan.SwappedAt(swap).Where(side => ReferenceEquals(side.Owner, other)).Select(side => side.Holding.ToString()).SingleOrDefault());
        Assert.Equal(left is null ? LifetimeRelease.AtExit : LifetimeRelease.Guarded, plan.ReleaseOf(slot));
    }

    [Fact]
    public void ASwapWithAnUntrackedLocationRenewsTheHandedOnField()
    {
        var (slot, read) = Slot(property: false);
        var local = f.Local("fresh", f.Shared);
        var swap = new SwapExpression(HandBuiltModel.Node(), read(), Ref(local), f.Void);
        var body = HandBuiltModel.Block(Declare(local, f.New(7, f.Shared)), Run(f.Call(TakeShared(), read())), Run(swap));
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.Equal([new SwappedHolding(slot, null, Holding.Owned)], plan.SwappedAt(swap));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(slot));
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("always", false)]
    [InlineData("branch", true)]
    public void AStoreInConstructionStateReleasesOnlyAnOldValueStillHeld(string handoff, bool guarded)
    {
        var type = f.RelevantStruct("Packed");
        var field = new Field("Packed", type, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        var take = new Method("Take", f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true });
        var passes = Run(f.Call(take, Ref(field)));
        var write = Store(field, Made(type));
        var body = handoff switch
        {
            "always" => HandBuiltModel.Block(passes, Run(write)),
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passes)), Run(write)),
            _ => HandBuiltModel.Block(Run(write)),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.Equal(handoff != "always", plan.Replaces(write, out _));
        Assert.Equal(guarded, plan.ReplacementFields.Contains(field));
    }

    [Theory]
    [InlineData(false, "handoff", "None")]
    [InlineData(true, "handoff", "None")]
    [InlineData(false, "branch", "Guarded")]
    [InlineData(true, "branch", "Guarded")]
    [InlineData(false, "replace", "Guarded")]
    [InlineData(true, "replace", "Guarded")]
    [InlineData(false, "untouched", "AtExit")]
    [InlineData(true, "untouched", "AtExit")]
    public void ATaskSlotIsCompletedOnThePathsThatLeaveItHeld(bool property, string path, string release)
    {
        var (slot, read) = Slot(property, f.Task);
        var use = new Method("Use", f.Void, [new Parameter("task", f.Task)], new MemberModifiers { IsStatic = true });
        var passed = Run(f.Call(use, read()));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), Fresh(f.Task), f.Task);
        var body = path switch
        {
            "handoff" => HandBuiltModel.Block(passed),
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passed))),
            "replace" => HandBuiltModel.Block(passed, Run(write)),
            _ => HandBuiltModel.Block(),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(body, drop, f.Holder);

        Assert.Equal(release, plan.ReleaseOf(slot).ToString());
        Assert.Equal(path == "replace", plan.MarksAfter(write).Any(mark => ReferenceEquals(mark.Owner, slot) && mark.Owned));
    }

    [Fact]
    public void AnInheritedLinearFieldExplicitlyDroppedByADerivedDropIsNoLongerOwed()
    {
        var parent = HandBuiltModel.Struct("Parent");
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = parent;
        var field = new Field("Kept", f.Token, default, default) { DeclaringType = parent };
        parent.FieldsList.Add(field);
        var body = HandBuiltModel.Block(Run(DropOf(Ref(field))));
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = child, Body = body };

        var plan = LocalLifetimes.Plan(body, drop, child);

        Assert.True(plan.Covers(field));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(field));
    }

    private Method TakeShared()
    {
        return new Method("Take", f.Void, [new Parameter("value", f.Shared)], new MemberModifiers { IsStatic = true });
    }

    private (object Slot, Func<Expression> Read) Slot(bool property, IMistType? held = null)
    {
        var type = held ?? f.Shared;
        if(property)
        {
            var note = new Property("Kept", type, default)
            {
                DeclaringType = f.Holder,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            f.Holder.PropertiesList.Add(note);
            return (note, () => new PropertyReferenceExpression(HandBuiltModel.Node(), note));
        }

        var field = new Field("Kept", type, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        return (field, () => Ref(field));
    }
}