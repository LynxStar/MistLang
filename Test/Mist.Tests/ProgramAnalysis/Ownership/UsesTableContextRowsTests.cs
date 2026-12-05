using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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
        var fetching = n.Static("Fetching", u.Pending, NestedFragments.Reading(n.Conn, Holder.Frozen));
        var kept = UsesFragments.Call(fetching, null);
        var keep = UsesFragments.Call(n.Static("Keep", u.F.Int32, MemberSignature.Nothing, new Parameter("task", u.Pending)), null, kept);
        var body = HandBuiltModel.Block(NestedFragments.Run(outside), NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(first), NestedFragments.Run(keep), between));

        var read = Assert.Single(Assert.Single(n.At(first, body)).Uses);

        Assert.Equal((new Place(c), UseAction.Freeze, UseRole.Installed, first, null), (read.Place, read.Action, read.Role, read.At, read.Until));
        Assert.Equal(new ReadThrough(n.Conn, fetch), read.For);
        Assert.Equal(new Lending(new Place(c), new ReadThrough(n.Conn, fetching)), ReportFactFragments.Subject(n.At(kept, body)));
        Assert.Equal(["d:Freeze"], UsesFragments.Uses(n.At(second, body)));
        Assert.Equal(new Place(new Installed(n.Conn, Holder.Frozen)), Assert.Single(Assert.Single(n.At(outside, body)).Uses).Place);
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

        Assert.Equal(new Place(read), Assert.Single(Assert.Single(n.At(called, body)).Uses).Place);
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

        Assert.All(reads, call => Assert.Equal(new Place(new Installed(n.Conn, Holder.Frozen)), Assert.Single(Assert.Single(n.At(call, body)).Uses).Place));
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

        var made = Assert.Single(UsesTable.WithExit(scope, n.View(outer)));

        Assert.Equal(["c:End", "x:Freeze", "tmp:Freeze"], UsesFragments.Uses(made));
        Assert.Equal(new Place(new Installed(n.Conn, Holder.Frozen)), made.Uses[2].Place);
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
        var trio = OwnedSlotFragments.Class("Trio", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(trio, "A", Dropping("A", Holder.Frozen));
        var b = Dropping("B", Holder.Borrowed);
        _ = OwnedSlotFragments.Hold(trio, "B", b);
        _ = OwnedSlotFragments.Hold(trio, "C", Dropping("C", Holder.Frozen));
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", trio)), u.Local("q", trio, Holder.Borrowed));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, scope);

        Assert.Equal(["q:End", "c:Borrow"], UsesFragments.Uses(UsesTable.WithExit(scope, n.View(outer))));
        Assert.Equal(new ReadThrough(n.Conn, b.MethodsList[0]), UsesTable.WithExit(scope, n.View(outer)).SelectMany(call => call.Uses).Last().For);
    }

    private ClassType Dropping(string name, Holder tier)
    {
        var type = OwnedSlotFragments.Class(name, new MemberModifiers { IsOwned = true });
        type.MethodsList.Add(n.Signed(new Method("Drop", u.F.Int32, [], default) { DeclaringType = type }, NestedFragments.Reading(n.Conn, tier)));
        return type;
    }

    [Fact]
    public void AValueWithNoDropOfItsOwnEndsByItsFieldsDropsWhichReadEachContextValueOnce()
    {
        var one = OwnedSlotFragments.Class("One", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(one, "A", Dropping("A", Holder.Frozen));
        var two = OwnedSlotFragments.Class("Two", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(two, "A", Dropping("A", Holder.Frozen));
        _ = OwnedSlotFragments.Hold(two, "B", Dropping("B", Holder.Borrowed));
        var scope = NestedFragments.With(
            UsesFragments.Ref(h),
            c,
            LendFragments.Declare(u.Local("p", one), UsesFragments.New(one, null, [])),
            LendFragments.Declare(u.Local("q", two), UsesFragments.New(two, null, [])));

        var left = n.At(scope.Body, scope, FlowStepKind.Leave);

        Assert.Equal([[], ["q:End", "c:Borrow"], ["p:End", "c:Freeze"], ["c:End"]], left.Select(UsesFragments.Uses));
        Assert.All(left.SelectMany(call => call.Uses).Where(use => use.Action != UseAction.End), read => Assert.Equal(UseRole.Installed, read.Role));
    }

    [Fact]
    public void AClosedTypeThatHoldsAFieldOfItsOwnTypeEndsByTheDropsOfItsOtherFields()
    {
        var node = OwnedSlotFragments.Class("Node<>", new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(node, node.Scope, "T");
        _ = OwnedSlotFragments.Hold(node, "Next", new ConstructedType(node, [item]));
        _ = OwnedSlotFragments.Hold(node, "Value", item);
        var plain = new ConstructedType(node, [u.F.Int32]);
        var nested = new ConstructedType(node, [new ConstructedType(node, [Dropping("Reader", Holder.Frozen)])]);
        var scope = NestedFragments.With(
            UsesFragments.Ref(h),
            c,
            LendFragments.Declare(u.Local("p", plain), UsesFragments.New(plain, null, [])),
            LendFragments.Declare(u.Local("q", nested), UsesFragments.New(nested, null, [])));

        var left = n.At(scope.Body, scope, FlowStepKind.Leave);

        Assert.Equal([[], ["q:End", "c:Freeze"], ["p:End"], ["c:End"]], left.Select(UsesFragments.Uses));
    }

    [Fact]
    public void ATypeWhoseFieldClosesItOverAnEverLargerArgumentEndsByTheDropsOfThoseArguments()
    {
        var pair = OwnedSlotFragments.Class("Pair<,>", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(pair, "First", DeclarationFragments.Parameter(pair, pair.Scope, "A"));
        _ = OwnedSlotFragments.Hold(pair, "Second", DeclarationFragments.Parameter(pair, pair.Scope, "B"));
        var chain = OwnedSlotFragments.Class("Chain<>", new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(chain, chain.Scope, "T");
        _ = OwnedSlotFragments.Hold(chain, "Next", new ConstructedType(chain, [new ConstructedType(pair, [item, Dropping("Extra", Holder.Frozen)])]));
        _ = OwnedSlotFragments.Hold(chain, "Value", item);
        chain.MethodsList.Add(new Method("Clone", chain, [], default) { DeclaringType = chain });
        var growing = new ConstructedType(chain, [Dropping("Reader", Holder.Borrowed)]);
        var plain = new ConstructedType(chain, [u.F.Int32]);
        var scope = NestedFragments.With(
            UsesFragments.Ref(h),
            c,
            LendFragments.Declare(u.Local("p", plain), UsesFragments.New(plain, null, [])),
            LendFragments.Declare(u.Local("q", growing), UsesFragments.New(growing, null, [])));
        var left = n.At(scope.Body, scope, FlowStepKind.Leave);

        Assert.Equal([[], ["q:End", "c:Borrow"], ["p:End", "c:Freeze"], ["c:End"]], left.Select(UsesFragments.Uses));
    }

    [Fact]
    public void ADefinitionMetAgainUnderOtherArgumentsEndsByTheDropsOfThoseArguments()
    {
        var box = OwnedSlotFragments.Class("Box<>", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(box, "Item", DeclarationFragments.Parameter(box, box.Scope, "T"));
        var rack = OwnedSlotFragments.Class("Rack", new MemberModifiers { IsOwned = true });
        _ = OwnedSlotFragments.Hold(rack, "Near", new ConstructedType(box, [Dropping("A", Holder.Frozen)]));
        _ = OwnedSlotFragments.Hold(rack, "Far", new ConstructedType(box, [Dropping("B", Holder.Borrowed)]));
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", rack)), u.Local("q", rack, Holder.Borrowed));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, scope);

        Assert.Equal(["q:End", "c:Borrow"], UsesFragments.Uses(UsesTable.WithExit(scope, n.View(outer))));
    }

    [Fact]
    public void ANestedDefinitionMetAgainUnderAnotherClosingOfItsEnclosingTypeEndsByTheDropsOfThatClosingsArguments()
    {
        var holder = OwnedSlotFragments.Class("Outer<>", new MemberModifiers { IsOwned = true });
        var item = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        var link = new DeclarationFragments().Class("Link", holder);
        link.Modifiers = link.Modifiers with { IsOwned = true };
        _ = OwnedSlotFragments.Hold(link, "Value", item);
        _ = OwnedSlotFragments.Hold(link, "Other", new ConstructedType(link, [], new ConstructedType(holder, [Dropping("Reader", Holder.Borrowed)])));
        var plain = new ConstructedType(link, [], new ConstructedType(holder, [u.F.Int32]));
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", plain)), u.Local("q", plain, Holder.Borrowed));
        var outer = NestedFragments.With(UsesFragments.Ref(h), c, scope);

        Assert.Equal(["q:End", "c:Borrow"], UsesFragments.Uses(UsesTable.WithExit(scope, n.View(outer))));
    }

    [Fact]
    public void AnOwnedParameterWhoseDropReadsContextEndsWithThatReadOfWhatTheMemberWasGiven()
    {
        var p = u.Local("p", Dropping("Reader", Holder.Frozen));
        var body = HandBuiltModel.Block();
        var read = new Installed(n.Conn, Holder.Frozen);
        n.Context.Add(read);

        var ended = UsesTable.Of(new FlowStep(FlowStepKind.Leave, body), n.View(body) with { Body = body, Parameters = [p] })[^1];

        Assert.Equal([new Place(p), new Place(read)], ended.Uses.Select(use => use.Place));
        Assert.Equal([UseAction.End, UseAction.Freeze], ended.Uses.Select(use => use.Action));
    }

    [Fact]
    public void ATemporaryAPatternsGetterYieldsEndsWithItsDropsContextRead()
    {
        var held = new Property("Held", Dropping("Reader", Holder.Frozen), default) { DeclaringType = u.Gauge };
        var condition = new IsPatternExpression(
            HandBuiltModel.Node(),
            UsesFragments.Ref(g),
            PatternFragments.Members(u.Gauge, null, PatternFragments.On(held, u.Gauge, PatternFragments.Test(held.Type))),
            u.F.Int32);
        var test = new IfStatement(condition, HandBuiltModel.Block(), null);
        var scope = NestedFragments.With(UsesFragments.Ref(h), c, test);

        var ended = Assert.Single(n.At(condition, scope, FlowStepKind.End));

        Assert.Equal(["tmp:End", "c:Freeze"], UsesFragments.Uses(ended));
        _ = Assert.IsType<PropertySubpattern>(ended.Uses[0].Place.Root);
    }

    [Fact]
    public void AnUntakenCallResultElementEndsWithItsDropsReadOfTheEnclosingContext()
    {
        var reader = Dropping("Reader", Holder.Frozen);
        var make = n.Static("MakePair", OwnedSlotFragments.Tuple(reader, u.F.Int32), MemberSignature.Nothing);
        var value = OwnedSlotFragments.Call(make);
        var ordinary = OwnedSlotFragments.Hold(HandBuiltModel.Class("Ordinary"), "Shared", u.Top);
        var shared = new FieldReferenceExpression(HandBuiltModel.Node(), ordinary);
        var spare = UsesFragments.Ref(u.Local("spare", u.F.Int32));
        var targets = OwnedSlotFragments.Literal(OwnedSlotFragments.Tuple(shared.Type, spare.Type), shared, spare);
        var assignment = OwnedSlotFragments.Assign(targets, value);
        var scope = NestedFragments.With(UsesFragments.Ref(h), c, NestedFragments.Run(assignment));
        var view = n.View(scope);
        var graph = FlowGraphBuilder.Build(scope);
        var evaluations = graph.Blocks.SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).ToArray();
        var produced = Assert.Single(evaluations, step => ReferenceEquals(step.Node, value));
        var calls = UsesTable.Of(Assert.Single(evaluations, step => ReferenceEquals(step.Node, assignment)), view);
        var refusal = Assert.Single(calls.SelectMany(call => call.Refused));
        var ended = Assert.Single(calls, call => call.Uses.Any(use => use.Action == UseAction.End));

        Assert.Equal(new Place(value), Assert.Single(UsesTable.Of(produced, view).SelectMany(call => call.Starts)));
        Assert.Equal(new Place(value), Assert.Single(calls.SelectMany(call => call.Uses), use => use.Action == UseAction.Move).Place);
        Assert.Equal(RowReason.Shared, refusal.Reason);
        Assert.Equal(new Place(refusal.At), ended.Uses[0].Place);
        Assert.Equal(["tmp:End", "c:Freeze"], UsesFragments.Uses(ended));
    }

    [Fact]
    public void ATemporaryAListPatternsElementOrSliceYieldsEndsWithItsDropsContextRead()
    {
        var reader = Dropping("Reader", Holder.Frozen);
        var count = new Property("Count", u.F.Int32, default) { DeclaringType = u.Gauge };
        var cut = new Method("Slice", reader, [new Parameter("start", u.F.Int32), new Parameter("length", u.F.Int32)], default) { DeclaringType = u.Gauge };
        var first = new ListPatternElement(PatternFragments.Test(reader), false, reader);
        var rest = new ListPatternElement(PatternFragments.Test(reader), true, reader);
        var list = new ListPattern(HandBuiltModel.Node(), [first, rest], u.Gauge)
        {
            Reads = new CountedIndexer(u.Indexer(u.Gauge, ThisTier.Frozen), u.F.Int32, count),
            Slice = new CountedSlice(count, null, cut),
        };
        var condition = new IsPatternExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), list, u.F.Int32);
        var scope = NestedFragments.With(UsesFragments.Ref(h), c, new IfStatement(condition, HandBuiltModel.Block(), null));

        var ended = n.At(condition, scope, FlowStepKind.End);

        Assert.Equal([["tmp:End", "c:Freeze"], ["tmp:End", "c:Freeze"]], ended.Select(UsesFragments.Uses));
        Assert.Equal([rest, first], ended.Select(call => call.Uses[0].Place.Root));
    }

    [Fact]
    public void AScopeThatTookAValueOfATypeParameterConstrainedOwnedEndsItAndHandsNothingBack()
    {
        var p = u.Local("p", u.F.Item.Type);
        var scope = NestedFragments.With(UsesFragments.Ref(p), u.Local("q", u.F.Item.Type, Holder.Borrowed));

        var ended = Assert.Single(Assert.Single(UsesTable.WithExit(scope, n.View(scope))).Uses);

        Assert.Equal((new Place(scope.Binding!), Holder.Owner, UseAction.End), (ended.Place, ended.Holder, ended.Action));
    }

    [Fact]
    public void AScopeOverAFieldOfATemporaryEndsThatTemporaryAfterItsOwnGrant()
    {
        var made = UsesFragments.Call(n.Static("Make", u.Gauge, MemberSignature.Nothing), null);
        var scope = NestedFragments.With(OwnedSlotFragments.Access(made, u.Inner), null);
        var copied = NestedFragments.With(OwnedSlotFragments.Access(UsesFragments.Call(n.Static("Make", u.Gauge, MemberSignature.Nothing), null), u.V), null);

        var left = UsesTable.WithExit(scope, n.View(scope));

        Assert.Equal(2, left.Length);
        Assert.Equal<object>([scope], left[0].Releases);
        Assert.Empty(left[0].Uses);
        Assert.Equal((new Place(made), UseAction.End), (Assert.Single(left[1].Uses).Place, left[1].Uses[0].Action));
        Assert.Equal(["tmp:End"], UsesFragments.Uses(UsesTable.WithExit(copied, n.View(copied))));
        Assert.Empty(n.Walk(HandBuiltModel.Block(scope)).Uses);
    }

    [Fact]
    public void AReadTypedByTheCalleesOwnTypeParameterIsMatchedByTheTypeTheCallClosedItTo()
    {
        var open = u.F.Item.Type;
        var fetch = n.Static("Fetch", u.F.Int32, NestedFragments.Reading(open, Holder.Frozen));
        fetch.ContextBindingsList.Add(new ContextBinding(open, "held"));
        InvocationExpression calling(params IMistType[] closed)
        {
            return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), fetch), [], u.F.Int32, fetch, []) { ContextTypes = closed };
        }

        var closed = calling(n.Conn);
        var other = calling(u.F.Engine);
        var named = new FunctionReferenceExpression(HandBuiltModel.Node(), null, fetch, u.Top) { ContextTypes = [n.Conn] };
        var box = OwnedSlotFragments.Class("Box", new MemberModifiers { IsOwned = true });
        var into = n.Signed(new Constructor("Box", box, [], default) { DeclaringType = box }, NestedFragments.Reading(open, Holder.Frozen));
        into.ContextBindingsList.Add(new ContextBinding(open, "held"));
        NewExpression making(IMistType read)
        {
            return new NewExpression(HandBuiltModel.Node(), box, [], into, [], []) { ContextTypes = [read] };
        }

        var made = making(n.Conn);
        var unread = making(u.F.Engine);
        var scope = NestedFragments.With(
            UsesFragments.Ref(h), c, NestedFragments.Run(closed), NestedFragments.Run(other), NestedFragments.Run(named), NestedFragments.Run(made), NestedFragments.Run(unread));

        Assert.Equal(["c:Freeze"], UsesFragments.Uses(n.At(closed, scope)));
        Assert.Equal(new Place(new Installed(u.F.Engine, Holder.Frozen)), Assert.Single(Assert.Single(n.At(other, scope)).Uses).Place);
        Assert.Equal<RowRefusal>([new RowRefusal(RowReason.Captured, named, n.Conn)], Assert.Single(n.At(named, scope)).Refused);
        Assert.Equal(["c:Freeze"], UsesFragments.Uses(n.At(made, scope)));
        Assert.Equal(new Place(new Installed(u.F.Engine, Holder.Frozen)), Assert.Single(Assert.Single(n.At(unread, scope)).Uses).Place);
    }

    [Fact]
    public void AnOperatorsOrAConversionsReadOfItsTypesParameterIsMatchedByTheTypeItsNodeClosedItTo()
    {
        var open = (TypeParameter)u.F.Item.Type;
        var closing = TypeSubstitution.Empty.With(open, n.Conn);
        var modifiers = new MemberModifiers { IsStatic = true };
        T reading<T>(T member)
            where T : Method
        {
            member.ContextBindingsList.Add(new ContextBinding(open, "held"));
            return n.Signed(member, NestedFragments.Reading(open, Holder.Frozen));
        }

        Expression one()
        {
            return HandBuiltModel.Literal(u.F.Int32, 1L);
        }

        var plus = reading(new Operator(OperatorKind.Plus, u.F.Int32, [new Parameter("l", u.F.Int32), new Parameter("r", u.F.Int32)], modifiers) { DeclaringType = u.F.Shelf });
        var minus = reading(new Operator(OperatorKind.Minus, u.F.Int32, [new Parameter("v", u.F.Int32)], modifiers) { DeclaringType = u.F.Shelf });
        var measure = reading(new CastOperator(u.F.Int32, new Parameter("v", u.F.Int32), true, modifiers) { DeclaringType = u.F.Shelf });
        ConversionFunction[] measured = [new ConversionFunction(measure, u.F.Int32, u.F.Int32) { Closing = closing }];
        Expression[] closed =
        [
            new BinaryExpression(HandBuiltModel.Node(), one(), BinaryOperatorKind.Add, one(), u.F.Int32) { Operator = plus, OperatorClosing = closing },
            new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, one(), u.F.Int32) { Operator = minus, OperatorClosing = closing },
            new CastExpression(HandBuiltModel.Node(), one(), u.F.Int32, measured, u.F.Int32),
            new ImplicitConversionExpression(HandBuiltModel.Node(), one(), u.F.Int32, measured),
        ];
        var total = UsesFragments.Ref(u.Local("total", u.F.Int32));
        closed =
        [
            .. closed,
            new CompoundAssignmentExpression(HandBuiltModel.Node(), total, BinaryOperatorKind.Add, one(), u.F.Int32, plus, IncrementForm.None) { OperatorClosing = closing },
        ];
        var unclosed = new BinaryExpression(HandBuiltModel.Node(), one(), BinaryOperatorKind.Add, one(), u.F.Int32) { Operator = plus };
        var scope = NestedFragments.With(UsesFragments.Ref(h), c, [.. closed.Append(unclosed).Select(NestedFragments.Run)]);

        Assert.All(closed, node => Assert.Equal(["c:Freeze"], UsesFragments.Uses(n.At(node, scope))));
        Assert.Equal(new Place(new Installed(open, Holder.Frozen)), Assert.Single(Assert.Single(n.At(unclosed, scope)).Uses).Place);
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