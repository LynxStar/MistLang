using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAWritableReturnedLocationDisplacesAStackOwner(bool byRef)
    {
        var owner = f.RelevantStruct("Container");
        owner.Modifiers = owner.Modifiers with { IsRef = true };
        var select = new Method("Select", owner, [], new MemberModifiers { IsStatic = true, IsRef = byRef }) { DeclaringType = f.Sink };
        var write = new AssignmentExpression(HandBuiltModel.Node(), f.Call(select), Fresh(owner), owner);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Run(write)));

        Assert.Equal(byRef, plan.Replaces(write, out _));
    }

    [Theory]
    [InlineData(false, "handoff", "Guarded")]
    [InlineData(true, "handoff", "Guarded")]
    [InlineData(false, "replace", "Guarded")]
    [InlineData(true, "replace", "Guarded")]
    [InlineData(false, "branch", "Guarded")]
    [InlineData(true, "branch", "Guarded")]
    [InlineData(false, "return", "Guarded")]
    [InlineData(true, "return", "Guarded")]
    [InlineData(false, "repeat", "Guarded")]
    [InlineData(true, "repeat", "Guarded")]
    [InlineData(false, "propagate", "Guarded")]
    [InlineData(true, "propagate", "Guarded")]
    [InlineData(false, "drop", "AtExit")]
    [InlineData(true, "drop", "AtExit")]
    [InlineData(false, "pass", "AtExit")]
    [InlineData(true, "pass", "AtExit")]
    [InlineData(false, "pass through switch", "AtExit")]
    [InlineData(true, "pass through switch", "AtExit")]
    [InlineData(false, "pass through coalesce", "AtExit")]
    [InlineData(true, "pass through coalesce", "AtExit")]
    public void ARelevantSlotsReleaseFollowsHandoffsAndSuccessfulStores(bool property, string path, string release)
    {
        var (slot, read) = Slot(property, path == "drop" ? f.Shared : null);
        var passed = read();
        var handoff = Run(DropOf(passed));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), f.New(7, f.Shared), f.Shared);
        var passedAgain = read();
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var body = path switch
        {
            "replace" => HandBuiltModel.Block(handoff, Run(write)),
            "branch" => HandBuiltModel.Block(handoff, f.If(HandBuiltModel.Block(Run(write)))),
            "return" => HandBuiltModel.Block(handoff, new ReturnStatement(null, f.Void), Run(write)),
            "repeat" => HandBuiltModel.Block(handoff, Run(write), Run(DropOf(passedAgain))),
            "propagate" => HandBuiltModel.Block(handoff, Run(write), Run(result.Propagate(f.Call(attempt), attempt.ReturnType))),
            "drop" => HandBuiltModel.Block(Run(DropOf(read()))),
            "pass" => HandBuiltModel.Block(Run(f.Call(TakeShared(), read()))),
            "pass through switch" => HandBuiltModel.Block(Run(f.Call(TakeShared(), f.Selected("switch", read(), f.New(8, f.Shared))))),
            "pass through coalesce" => HandBuiltModel.Block(Run(f.Call(TakeShared(), f.Selected("coalesce", read(), f.New(8, f.Shared))))),
            _ => HandBuiltModel.Block(handoff),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

        Assert.True(plan.Covers(slot));
        Assert.Equal(release, plan.ReleaseOf(slot).ToString());
        var stores = path is "replace" or "branch" or "propagate" or "repeat";
        Assert.Equal(stores && !property, plan.Replaces(write, out _));

        if(stores)
        {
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
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Run(DropOf(read())));
        var drop = f.HolderDrop(body);

        Assert.Equal(LifetimeRelease.Guarded, LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder).ReleaseOf(slot));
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
        var body = HandBuiltModel.Block(Run(DropOf(passed)), store);
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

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
        var body = HandBuiltModel.Block(Run(DropOf(read())), Declare(f.Local("taken", f.Shared), take));
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

        Assert.True(plan.Covers(slot));
        Assert.DoesNotContain(plan.MarksAfter(take), mark => mark.Owned);
    }

    [Theory]
    [InlineData("none", null, null)]
    [InlineData("branch", "Owned", "Owned, Unowned")]
    public void ASwapExchangesWhatEachFieldOwes(string handoff, string? left, string? right)
    {
        var (slot, read) = Slot(property: false);
        var other = new Field("Other", f.Optional(f.Shared), default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(other);
        var swap = new SwapExpression(HandBuiltModel.Node(), read(), Ref(other), f.Void);
        var passes = Run(DropOf(read()));
        var body = handoff switch
        {
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passes)), Run(swap)),
            _ => HandBuiltModel.Block(Run(swap)),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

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
        var body = HandBuiltModel.Block(Declare(local, f.New(7, f.Shared)), Run(DropOf(read())), Run(swap));
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

        Assert.Equal([new SwappedHolding(slot, null, Holding.Owned)], plan.SwappedAt(swap));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(slot));
    }

    [Theory]
    [InlineData("none", false)]
    [InlineData("branch", true)]
    public void AStoreInConstructionStateReleasesOnlyAnOldValueStillHeld(string handoff, bool guarded)
    {
        var present = f.RelevantStruct("Packed");
        var type = f.Optional(present);
        var field = new Field("Packed", type, default, default) { DeclaringType = f.Holder };
        f.Holder.FieldsList.Add(field);
        var passes = Run(DropOf(Ref(field)));
        var write = Store(field, Made(present));
        var body = handoff switch
        {
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passes)), Run(write)),
            _ => HandBuiltModel.Block(Run(write)),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

        Assert.True(plan.Replaces(write, out _));
        Assert.Equal(guarded, plan.ReplacementFields.Contains(field));
    }

    [Theory]
    [InlineData(false, "pass", "AtExit")]
    [InlineData(true, "pass", "AtExit")]
    [InlineData(false, "branch", "AtExit")]
    [InlineData(true, "branch", "AtExit")]
    [InlineData(false, "replace", "Guarded")]
    [InlineData(true, "replace", "Guarded")]
    [InlineData(false, "untouched", "AtExit")]
    [InlineData(true, "untouched", "AtExit")]
    public void ATaskSlotIsCompletedWhereverItWasPassed(bool property, string path, string release)
    {
        var (slot, read) = Slot(property, f.Task);
        var use = new Method("Use", f.Void, [new Parameter("task", f.Task)], new MemberModifiers { IsStatic = true });
        var passed = Run(f.Call(use, read()));
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), Fresh(f.Task), f.Task);
        var body = path switch
        {
            "pass" => HandBuiltModel.Block(passed),
            "branch" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(passed))),
            "replace" => HandBuiltModel.Block(passed, Run(write)),
            _ => HandBuiltModel.Block(),
        };
        var drop = f.HolderDrop(body);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, f.Holder);

        Assert.Equal(release, plan.ReleaseOf(slot).ToString());
        Assert.Equal(path == "replace", plan.MarksAfter(write).Any(mark => ReferenceEquals(mark.Owner, slot) && mark.Owned));
    }

    [Theory]
    [InlineData("local function")]
    [InlineData("lambda")]
    public void AStoreInANestedBodyReleasesWhatTheFieldStillHolds(string nested)
    {
        var (_, read) = Slot(property: false);
        var write = new AssignmentExpression(HandBuiltModel.Node(), read(), f.New(7, f.Shared), f.Optional(f.Shared));
        var refill = new Method("Refill", f.Void, [], default) { Body = HandBuiltModel.Block(Run(write)), DeclarationNode = HandBuiltModel.Node() };
        Statement holder = nested == "lambda"
            ? Run(f.Lambda(HandBuiltModel.Block(Run(write))))
            : new LocalFunctionStatement(refill, []);
        var body = HandBuiltModel.Block(holder);

        Assert.True(LocalLifetimes.Plan(new FlowGraphs(), body, f.HolderDrop(body), f.Holder).Replaces(write, out _));
    }

    [Theory]
    [InlineData(true, false, "AtExit")]
    [InlineData(false, false, "None")]
    [InlineData(true, true, "None")]
    public void AnAuthoredSetterDoesNotChangeWhatAnAutomaticGetterPasses(bool automaticGetter, bool returned, string release)
    {
        var type = f.Optional(f.Shared);
        var getter = new PropertyAccessor { IsAuto = automaticGetter };
        var property = new Property("Kept", type, default) { DeclaringType = f.Holder, Getter = getter, Setter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        f.Holder.PropertiesList.Add(property);
        if(!automaticGetter)
        {
            getter.ExpressionBody = new BackingFieldReferenceExpression(HandBuiltModel.Node(), property);
        }

        var read = new PropertyReferenceExpression(HandBuiltModel.Node(), property);
        var drop = f.HolderDrop(HandBuiltModel.Block(returned ? Return(read) : Run(f.Call(TakeShared(), read))));
        var released = DropInsertion.ReleasedStorage(drop, f.Holder, LifetimePlan.Empty).Where(owed => ReferenceEquals(owed.Slot.Property, property));

        Assert.Equal(release, released.Select(owed => owed.Release.ToString()).SingleOrDefault("None"));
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

        var plan = LocalLifetimes.Plan(new FlowGraphs(), body, drop, child);

        Assert.True(plan.Covers(field));
        Assert.Equal(LifetimeRelease.None, plan.ReleaseOf(field));
    }

    [Theory]
    [InlineData("forward", true)]
    [InlineData("conditional", true)]
    [InlineData("refill", false)]
    public void AWrittenLambdaParameterReplacesOnlyAValueItStillHolds(string path, bool replaces)
    {
        var parameter = f.Local("item", f.Optional(f.Shared));
        var forward = Run(f.Call(TakeShared(), Ref(parameter)));
        var assignment = Assign(parameter, Made(f.Shared));
        var write = Run(assignment);
        var body = path switch
        {
            "conditional" => HandBuiltModel.Block(write, f.If(HandBuiltModel.Block(forward))),
            "refill" => HandBuiltModel.Block(forward, write),
            _ => HandBuiltModel.Block(write, forward),
        };
        var type = f.Model.Interner.GetOrCreateFunctionType([parameter.Type], f.Void);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [parameter], null, body, false, type);

        var plan = LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("action", type), lambda)));

        Assert.Equal(replaces, plan.Replaces(assignment, out _));
        Assert.Equal(LifetimeRelease.Guarded, plan.ReleaseOf(parameter));
    }

    [Theory]
    [InlineData("ignored", "AtExit")]
    [InlineData("forwarded", "None")]
    [InlineData("conditional", "Guarded")]
    [InlineData("returned", "None")]
    [InlineData("viewed", "Guarded")]
    public void AnUnwrittenLambdaParameterOwesOnlyThePathsThatKeepIt(string path, string release)
    {
        var parameter = f.Local("item", f.Optional(f.Shared));
        var view = f.Local("held", f.Shared);
        Statement forward = path == "returned" ? Return(Ref(parameter)) : Run(f.Call(TakeShared(), Ref(parameter)));
        var body = path switch
        {
            "ignored" => HandBuiltModel.Block(),
            "viewed" => HandBuiltModel.Block(new IfStatement(f.Is(Ref(parameter), view), HandBuiltModel.Block(Run(f.Call(TakeShared(), Ref(view)))), null, conditionBinds: true)),
            "conditional" => HandBuiltModel.Block(f.If(HandBuiltModel.Block(forward))),
            _ => HandBuiltModel.Block(forward),
        };

        Assert.Equal(release, LambdaRelease(parameter, null, body, path == "returned"));
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "AtExit")]
    public void AnExpressionLambdaHandsOnTheParameterItReturns(bool returned, string release)
    {
        var parameter = f.Local("item", f.Optional(f.Shared));

        Assert.Equal(release, LambdaRelease(parameter, returned ? Ref(parameter) : Made(f.Shared), null, true));
    }

    private string LambdaRelease(LocalVariable parameter, Expression? result, Block? body, bool returns)
    {
        var type = f.Model.Interner.GetOrCreateFunctionType([parameter.Type], returns ? parameter.Type : f.Void);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [parameter], result, body, false, type);
        return LocalLifetimes.Plan(new FlowGraphs(), HandBuiltModel.Block(Declare(f.Local("action", type), lambda))).ReleaseOf(parameter).ToString();
    }

    private Method TakeShared()
    {
        return new Method("Take", f.Void, [new Parameter("value", f.Optional(f.Shared))], new MemberModifiers { IsStatic = true });
    }

    private (object Slot, Func<Expression> Read) Slot(bool property, IMistType? held = null)
    {
        var type = held ?? f.Optional(f.Shared);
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