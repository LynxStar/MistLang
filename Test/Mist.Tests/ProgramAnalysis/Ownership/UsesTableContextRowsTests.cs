using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableContextRowsTests
{
    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly LocalVariable h;
    private readonly LocalVariable c;
    private readonly LocalVariable e;
    private readonly LocalVariable g;

    public UsesTableContextRowsTests()
    {
        u = n.U;
        h = u.Local("h", n.Conn);
        c = u.Local("c", n.Conn, Holder.Borrowed);
        e = u.Local("e", u.F.Engine);
        g = u.Local("g", u.Gauge);
    }

    [Fact]
    public void AWithOverAnOwnersNameMovesTheValueIntoTheScopesPlace()
    {
        var scope = NestedFragments.With(UsesFragments.Ref(h), c);

        var made = Assert.Single(n.At(scope, kind: FlowStepKind.Run));
        var taken = Assert.Single(made.Uses);

        Assert.Equal((new Place(h), UseAction.Move, UseRole.Installed, scope.Value), (taken.Place, taken.Action, taken.Role, taken.At));
        Assert.Equal<Place>([new Place(c)], made.Starts);
        Assert.Empty(n.At(scope, kind: FlowStepKind.Introduce, variable: c));
        Assert.True(UsesTable.TakesValue(scope, n.View(scope)));
    }

    [Fact]
    public void AWithOverATemporaryTakesItAndAScopeThatNamesNoBindingHoldsItAtBorrowed()
    {
        var scope = NestedFragments.With(UsesFragments.Call(n.Static("Make", n.Conn, MemberSignature.Nothing), null), null);

        var made = Assert.Single(n.At(scope, kind: FlowStepKind.Run));

        Assert.Equal(["tmp:Move"], UsesFragments.Uses(made));
        Assert.Equal<Place>([new Place(new Installed(scope, Holder.Borrowed))], made.Starts);
    }

    [Fact]
    public void AWithOverALeaseAFieldOrThisIsAGrantToTheScopeAtTheScopesTier()
    {
        var lease = u.Local("l", n.Conn, Holder.Frozen);
        var named = NestedFragments.With(UsesFragments.Ref(lease), u.Local("b", n.Conn, Holder.Frozen));
        var field = NestedFragments.With(OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Inner), u.Local("i", u.F.Engine, Holder.Borrowed));
        var self = NestedFragments.With(new ThisExpression(HandBuiltModel.Node(), u.Gauge), null);

        var lent = Assert.Single(Assert.Single(n.At(named, kind: FlowStepKind.Run)).Uses);
        var held = Assert.Single(n.At(self, kind: FlowStepKind.Run));

        Assert.Equal((new Place(lease), UseAction.Freeze, named.Binding, UseRole.Installed), (lent.Place, lent.Action, lent.Until, lent.Role));
        Assert.False(UsesTable.TakesValue(named, n.View(named)));
        Assert.Equal(["g.Inner:Borrow"], UsesFragments.Uses(n.At(field, kind: FlowStepKind.Run)));
        Assert.Equal(["this:Freeze"], UsesFragments.Uses(held));
        Assert.Same(self, Assert.Single(held.Uses).Until);
        Assert.Equal<Place>([new Place(new Installed(self, Holder.Frozen))], held.Starts);
    }

    [Fact]
    public void AScopeThatNamesNoBindingHoldsALeaseAtTheTierTheViewGivesItAndNeverAboveAReadonlySource()
    {
        var lease = u.Local("l", n.Conn, Holder.Borrowed);
        var view = u.Local("v", n.Conn, Holder.ReadonlyRef);
        var changing = NestedFragments.With(UsesFragments.Ref(lease), null);
        var viewing = NestedFragments.With(UsesFragments.Ref(view), null);
        var given = new Installed(changing, Holder.Borrowed);
        n.Context.Add(given);

        var made = Assert.Single(n.At(changing, kind: FlowStepKind.Run));

        Assert.Equal(["l:Borrow"], UsesFragments.Uses(made));
        Assert.Equal<Place>([new Place(given)], made.Starts);
        Assert.Equal(["v:LiveView"], UsesFragments.Uses(n.At(viewing, kind: FlowStepKind.Run)));
    }

    [Fact]
    public void InsideAScopeTheBindingAndTheHoldersNameBothNameTheScopesPlace()
    {
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", n.Conn));
        var through = UsesFragments.Call(look, null, UsesFragments.Ref(h));
        var bound = UsesFragments.Call(look, null, UsesFragments.Ref(c));
        var after = UsesFragments.Call(look, null, UsesFragments.Ref(h));
        var body = HandBuiltModel.Block(NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(through), NestedFragments.Run(bound)), NestedFragments.Run(after));

        var inside = Assert.Single(Assert.Single(n.At(through, body)).Uses);

        Assert.Equal((new Place(c), Holder.Borrowed, UseAction.Freeze), (inside.Place, inside.Holder, inside.Action));
        Assert.Equal(["c:Freeze"], UsesFragments.Uses(n.At(bound, body)));
        Assert.Equal(["h:Freeze"], UsesFragments.Uses(n.At(after, body)));
    }

    [Fact]
    public void AFieldAScopeTookIsNamedByItsPathAndByTheFieldsUnderItAndItsSiblingIsNot()
    {
        Expression inner()
        {
            return OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.Inner);
        }

        var whole = UsesFragments.Call(n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", u.F.Engine)), null, inner());
        var under = OwnedSlotFragments.Access(inner(), u.F.Rpm);
        var sibling = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.V);
        var scope = NestedFragments.With(inner(), null, NestedFragments.Run(whole), NestedFragments.Run(under), NestedFragments.Run(sibling));
        var held = new Place(new Installed(scope, Holder.Frozen));

        Assert.Equal(["this.Inner:Freeze"], UsesFragments.Uses(n.At(scope, kind: FlowStepKind.Run)));
        Assert.Equal((held, Holder.Frozen), (Assert.Single(Assert.Single(n.At(whole, scope)).Uses).Place, Assert.Single(Assert.Single(n.At(whole, scope)).Uses).Holder));
        Assert.Equal(held.Field(u.F.Rpm), Assert.Single(Assert.Single(n.At(under, scope)).Uses).Place);
        Assert.Equal(["this.V:Read"], UsesFragments.Uses(n.At(sibling, scope)));
    }

    [Fact]
    public void ASecondInstallationOfAnInstalledValueIsAMoveItsHolderRefuses()
    {
        var again = NestedFragments.With(UsesFragments.Ref(h), u.Local("b", n.Conn, Holder.Borrowed));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, again);

        var moved = Assert.Single(Assert.Single(n.At(again, outer, FlowStepKind.Run)).Uses);

        Assert.Equal((new Place(c), Holder.Borrowed, UseAction.Move, UseRole.Installed), (moved.Place, moved.Holder, moved.Action, moved.Role));
        Assert.False(OwnershipTable.HolderAllows(moved.Holder, moved.Action, fieldsFollowed: 0));

        var nested = NestedFragments.With(UsesFragments.Ref(h), u.Local("d", n.Conn, Holder.Borrowed));
        var nameless = NestedFragments.With(UsesFragments.Ref(h), null, nested);
        var through = Assert.Single(Assert.Single(n.At(nested, nameless, FlowStepKind.Run)).Uses);

        Assert.Equal(
            (new Place(new Installed(nameless, Holder.Borrowed)), Holder.Borrowed, UseAction.Move, UseRole.Installed),
            (through.Place, through.Holder, through.Action, through.Role));
    }

    [Fact]
    public void ANameTwoScopesCoverNamesThePlaceOfTheInnermostOne()
    {
        var lease = u.Local("l", n.Conn, Holder.Frozen);
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", n.Conn));
        var through = UsesFragments.Call(look, null, UsesFragments.Ref(lease));
        var inner = NestedFragments.With(UsesFragments.Ref(lease), u.Local("b", n.Conn, Holder.Frozen), NestedFragments.Run(through));
        var outer = NestedFragments.With(UsesFragments.Ref(lease), u.Local("o", n.Conn, Holder.Frozen), inner);

        Assert.Equal(["o:Freeze"], UsesFragments.Uses(n.At(inner, outer, FlowStepKind.Run)));
        Assert.Equal(["b:Freeze"], UsesFragments.Uses(n.At(through, outer)));
    }

    [Fact]
    public void ALeaseDeclaredFromAnInstalledValueIsInstalledAsAnyLeaseIs()
    {
        var lease = u.Local("l", n.Conn, Holder.Frozen);
        var nested = NestedFragments.With(UsesFragments.Ref(lease), u.Local("b", n.Conn, Holder.Frozen));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, LendFragments.Declare(lease, UsesFragments.Ref(c)), nested);

        Assert.Equal(["l:Freeze"], UsesFragments.Uses(n.At(nested, outer, FlowStepKind.Run)));
    }

    [Fact]
    public void AContextReadIsALeaseOfTheInnermostInstallationOfItsTypeForTheCall()
    {
        var fetch = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var outside = UsesFragments.Call(fetch, null);
        var first = UsesFragments.Call(fetch, null);
        var second = UsesFragments.Call(fetch, null);
        var innermost = NestedFragments.With(UsesFragments.Ref(u.Local("k", n.Conn)), u.Local("d", n.Conn, Holder.Borrowed), NestedFragments.Run(second));
        var between = NestedFragments.With(UsesFragments.Ref(e), u.Local("x", u.F.Engine, Holder.Borrowed), innermost);
        var body = HandBuiltModel.Block(NestedFragments.Run(outside), NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(first), between));

        var read = Assert.Single(Assert.Single(n.At(first, body)).Uses);

        Assert.Equal((new Place(c), UseAction.Freeze, UseRole.Installed, first, null), (read.Place, read.Action, read.Role, read.At, read.Until));
        Assert.Equal(["d:Freeze"], UsesFragments.Uses(n.At(second, body)));
        Assert.Empty(UsesFragments.Uses(n.At(outside, body)));
    }

    [Fact]
    public void AReadThatChangesTheValueBorrowsItAndAReadUnderAReadonlyInstallationIsNoStrongerThanIt()
    {
        var bump = n.Static("Bump", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Borrowed));
        var fetch = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var changing = UsesFragments.Call(bump, null);
        var reading = UsesFragments.Call(fetch, null);
        var refused = UsesFragments.Call(bump, null);
        var viewed = NestedFragments.With(UsesFragments.Ref(u.Local("l", n.Conn, Holder.ReadonlyRef)), u.Local("v", n.Conn, Holder.ReadonlyRef), NestedFragments.Run(reading), NestedFragments.Run(refused));
        var body = HandBuiltModel.Block(NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(changing)), viewed);

        var beyond = Assert.Single(Assert.Single(n.At(refused, body)).Uses);

        Assert.Equal(["c:Borrow"], UsesFragments.Uses(n.At(changing, body)));
        Assert.Equal(["v:LiveView"], UsesFragments.Uses(n.At(reading, body)));
        Assert.Equal((Holder.ReadonlyRef, UseAction.Borrow), (beyond.Holder, beyond.Action));
        Assert.False(OwnershipTable.HolderAllows(beyond.Holder, beyond.Action, fieldsFollowed: 0));
    }

    [Fact]
    public void WhatTheMemberReadsAndDidNotInstallIsOnePlaceWhetherOrNotAClauseNamesIt()
    {
        var clause = new LocalVariable("conn", n.Conn) { IsContextBound = true, IsClauseBound = true };
        var called = UsesFragments.Call(n.Static("Fetch", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen)), null);
        var named = UsesFragments.Call(n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("borrowed", n.Conn)), null, UsesFragments.Ref(clause));
        var body = HandBuiltModel.Block(NestedFragments.Run(called), NestedFragments.Run(named));
        var read = new Installed(n.Conn, Holder.Frozen);

        Assert.Empty(UsesFragments.Uses(n.At(called, body)));
        Assert.Equal(["conn:Borrow"], UsesFragments.Uses(n.At(named, body)));

        n.Context.Add(read);
        var inherited = Assert.Single(Assert.Single(n.At(called, body)).Uses);
        var through = Assert.Single(Assert.Single(n.At(named, body)).Uses);

        Assert.Equal((new Place(read), Holder.Frozen, UseAction.Freeze, UseRole.Installed), (inherited.Place, inherited.Holder, inherited.Action, inherited.Role));
        Assert.Equal((new Place(read), Holder.Frozen, UseAction.Borrow), (through.Place, through.Holder, through.Action));
    }

    [Fact]
    public void ANestedBodyIsItsOwnMemberForAScopeAroundIt()
    {
        var fetch = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var look = n.Static("Look", u.F.Int32, MemberSignature.Nothing, UsesFragments.Taking("frozen", n.Conn));
        InvocationExpression[] reads = [UsesFragments.Call(fetch, null), UsesFragments.Call(fetch, null), UsesFragments.Call(fetch, null)];
        InvocationExpression[] names = [.. reads.Select(_ => UsesFragments.Call(look, null, UsesFragments.Ref(h)))];
        var body = NestedFragments.With(
            UsesFragments.Ref(h),
            c,
            NestedFragments.Run(n.Lambda(MemberSignature.Nothing, reads[0])),
            NestedFragments.Run(n.Lambda(MemberSignature.Nothing, names[0])),
            LendFragments.Local("Helper", u.F.Int32, HandBuiltModel.Block(NestedFragments.Run(reads[1]), NestedFragments.Run(names[1]))),
            NestedFragments.Run(new AsyncBlockExpression(
                HandBuiltModel.Node(), HandBuiltModel.Block(NestedFragments.Run(reads[2]), NestedFragments.Run(names[2])), u.Pending, isValueTask: false)));
        var read = new Installed(n.Conn, Holder.Borrowed);

        Assert.All(reads, call => Assert.Empty(UsesFragments.Uses(n.At(call, body))));
        Assert.All(names, call => Assert.Equal(["h:Freeze"], UsesFragments.Uses(n.At(call, body))));

        n.Context.Add(read);

        Assert.All(reads, call => Assert.Equal(new Place(read), Assert.Single(Assert.Single(n.At(call, body)).Uses).Place));
    }

    [Fact]
    public void AtItsExitAScopeEndsAValueWhoseTypeHasADropAndReturnsNothingToItsHolder()
    {
        var scope = NestedFragments.With(UsesFragments.Ref(h), c);

        var ended = Assert.Single(Assert.Single(UsesTable.WithExit(scope, n.View(scope))).Uses);

        Assert.Equal((new Place(c), Holder.Owner, UseAction.End, UseRole.Installed, scope), (ended.Place, ended.Holder, ended.Action, ended.Role, ended.At));
    }

    [Fact]
    public void TheDropThatEndsAnInstalledValueReadsWhatIsInContextAroundItsScope()
    {
        _ = n.Signed(n.Close, new MemberSignature(ThisTier.Borrowed, [new ContextRead(u.F.Engine, Holder.Frozen), new ContextRead(n.Conn, Holder.Frozen)], false, []));
        var scope = NestedFragments.With(UsesFragments.Ref(h), c);
        var outer = NestedFragments.With(UsesFragments.Ref(e), u.Local("x", u.F.Engine, Holder.Borrowed), scope);

        Assert.Equal(["c:End", "x:Freeze"], UsesFragments.Uses(UsesTable.WithExit(scope, n.View(outer))));
    }

    [Fact]
    public void AValueHasADropWhereAFieldABaseAnElementOrDotNetGivesItOne()
    {
        var pool = OwnedSlotFragments.Class("Pool", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(pool, "Held", n.Conn);
        var line = OwnedSlotFragments.Class("Line", default);
        line.BaseType = n.Conn;
        var stream = HandBuiltModel.Class("Stream");
        stream.HasDrop = true;
        stream.IsDisposableDrop = true;
        var file = OwnedSlotFragments.Class("File", new MemberModifiers { IsOwned = true });
        file.BaseType = stream;
        _ = OwnedSlotFragments.Hold(file, "Size", u.F.Int32);

        Assert.All<IMistType>([pool, line, OwnedSlotFragments.Tuple(n.Conn, u.F.Int32), file], type =>
        {
            var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", type)), u.Local("q", type, Holder.Borrowed));
            var ended = Assert.Single(Assert.Single(UsesTable.WithExit(scope, n.View(scope))).Uses);

            Assert.Equal((new Place(scope.Binding!), Holder.Owner, UseAction.End), (ended.Place, ended.Holder, ended.Action));
        });
    }

    [Fact]
    public void ADropMadeOfSeveralFieldsDropsReadsEachContextValueOnceAtTheStrongestTierAmongThem()
    {
        ClassType dropping(string name, Holder tier)
        {
            var type = OwnedSlotFragments.Class(name, new MemberModifiers { IsOwned = true });
            type.MethodsList.Add(n.Signed(new Method("Drop", u.F.Int32, [], default) { DeclaringType = type }, NestedFragments.Reading(n.Conn, tier)));
            return type;
        }

        var trio = OwnedSlotFragments.Class("Trio", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(trio, "A", dropping("A", Holder.Frozen));
        _ = OwnedSlotFragments.Hold(trio, "B", dropping("B", Holder.Borrowed));
        _ = OwnedSlotFragments.Hold(trio, "C", dropping("C", Holder.Frozen));
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", trio)), u.Local("q", trio, Holder.Borrowed));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, scope);

        Assert.Equal(["q:End", "c:Borrow"], UsesFragments.Uses(UsesTable.WithExit(scope, n.View(outer))));
    }

    [Fact]
    public void AtItsExitAValueWithNoDropGoesBackToItsHolderAndATemporaryEnds()
    {
        var back = NestedFragments.With(UsesFragments.Ref(e), u.Local("x", u.F.Engine, Holder.Borrowed));
        var fresh = NestedFragments.With(UsesFragments.Call(n.Static("Make", u.F.Engine, MemberSignature.Nothing), null), null);

        var returned = Assert.Single(Assert.Single(UsesTable.WithExit(back, n.View(back))).Uses);
        var ended = Assert.Single(Assert.Single(UsesTable.WithExit(fresh, n.View(fresh))).Uses);

        Assert.Equal((new Place(e), Holder.Owner, UseAction.Replace, UseRole.Installed), (returned.Place, returned.Holder, returned.Action, returned.Role));
        Assert.Equal((new Place(new Installed(fresh, Holder.Borrowed)), Holder.Owner, UseAction.End), (ended.Place, ended.Holder, ended.Action));
    }

    [Fact]
    public void AtItsExitAScopeOverALeaseEndsTheGrantItHeld()
    {
        var lease = u.Local("l", n.Conn, Holder.Frozen);
        var named = NestedFragments.With(UsesFragments.Ref(lease), u.Local("b", n.Conn, Holder.Frozen));
        var nameless = NestedFragments.With(UsesFragments.Ref(lease), null);

        var released = Assert.Single(UsesTable.WithExit(named, n.View(named)));

        Assert.Equal<object>([named.Binding!], released.Releases);
        Assert.Empty(released.Uses);
        Assert.Equal<object>([nameless], Assert.Single(UsesTable.WithExit(nameless, n.View(nameless))).Releases);
    }

    [Fact]
    public void AWithOverAValueThatIsNotOwnedMakesNoUseAndIsNoInstallationToRead()
    {
        var counts = UsesFragments.Call(n.Static("Count", u.F.Int32, NestedFragments.Reading(u.F.Int32, Holder.Frozen)), null);
        var scope = NestedFragments.With(HandBuiltModel.Literal(u.F.Int32, 1L), null, NestedFragments.Run(counts));
        var read = OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.V);
        var field = NestedFragments.With(OwnedSlotFragments.Access(new ThisExpression(HandBuiltModel.Node(), u.Gauge), u.V), null, NestedFragments.Run(read));

        Assert.Empty(n.At(scope, kind: FlowStepKind.Run));
        Assert.Empty(UsesTable.WithExit(scope, n.View(scope)));
        Assert.Empty(UsesFragments.Uses(n.At(counts, scope)));
        Assert.Equal(["this.V:Read"], UsesFragments.Uses(n.At(read, field)));
    }
}