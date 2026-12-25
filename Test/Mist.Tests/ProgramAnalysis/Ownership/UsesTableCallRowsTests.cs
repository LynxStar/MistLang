using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableCallRowsTests
{
    private static readonly MemberModifiers Foreign = new() { IsStatic = true, IsClrProjected = true };

    private readonly UsesFragments u = new();
    private readonly LocalVariable g;
    private readonly LocalVariable e;

    public UsesTableCallRowsTests()
    {
        g = u.Local("g", u.Gauge);
        e = u.Local("e", u.F.Engine);
    }

    [Fact]
    public void ACallUsesItsReceiverAtTheLevelOfTheMemberCalled()
    {
        string[] at(ThisTier level)
        {
            return UsesFragments.Uses(u.At(UsesFragments.Call(u.Method(u.Gauge, "M", u.F.Int32, level), UsesFragments.Ref(g))));
        }

        Assert.Equal(["g:LiveView"], at(ThisTier.ReadonlyRef));
        Assert.Equal(["g:Freeze"], at(ThisTier.Frozen));
        Assert.Equal(["g:Borrow"], at(ThisTier.Borrowed));
        Assert.Equal(["g:Move"], at(ThisTier.Owned));
    }

    [Fact]
    public void TheReceiversUseIsMarkedAsTheReceivers()
    {
        var mix = u.Method(u.Gauge, "Mix", u.F.Int32, ThisTier.Borrowed, default, UsesFragments.Taking("frozen", u.F.Engine));
        var call = UsesFragments.Call(mix, UsesFragments.Ref(g), UsesFragments.Ref(e));

        var uses = Assert.Single(u.At(call)).Uses;

        Assert.Equal([UseRole.Receiver, UseRole.Operand], uses.Select(use => use.Role));
        Assert.Equal([mix, mix.ParametersList[0]], uses.Select(use => use.For));
        Assert.Equal(["g:Borrow", "e:Freeze"], uses.Select(use => $"{UsesFragments.Name(use.Place)}:{use.Action}"));
    }

    [Fact]
    public void DropOnALinearValueTakesItWhateverLevelItsSignatureStates()
    {
        var drop = u.Method(u.F.Ticket, "Drop", u.F.Int32, ThisTier.Borrowed);

        Assert.Equal(["k:Move"], UsesFragments.Uses(u.At(UsesFragments.Call(drop, UsesFragments.Ref(u.Local("k", u.F.Ticket))))));
    }

    [Fact]
    public void AnArgumentIsUsedByTheTierItsParameterWrites()
    {
        string[] passed(string tier)
        {
            return UsesFragments.Uses(u.At(UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking(tier, u.F.Engine)), null, UsesFragments.Ref(e))));
        }

        Assert.Equal(["e:Move"], passed("owned"));
        Assert.Equal(["e:Borrow"], passed("borrowed"));
        Assert.Equal(["e:Freeze"], passed("frozen"));
        Assert.Equal(["e:LiveView"], passed("readonly ref"));
        Assert.Equal(["e:SlotBorrow"], passed("borrowed ref"));
    }

    [Fact]
    public void AnOwnedValueHandedWhereNoTierIsWrittenIsRefusedAndMakesNoUse()
    {
        var untiered = u.At(UsesFragments.Call(u.Static("Take", u.F.Int32, new Parameter("p", u.F.Engine)), null, UsesFragments.Ref(e)));
        var ordinary = u.At(UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking("borrowed", u.Top)), null, UsesFragments.Ref(e)));
        var byRef = u.At(UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking("ref", u.F.Engine)), null, UsesFragments.Ref(e)));
        var filled = u.At(UsesFragments.Call(u.Static("Fill", u.F.Int32, UsesFragments.Taking("out", u.F.Engine)), null, UsesFragments.Ref(e)));

        Assert.Equal([RowReason.Shared], UsesFragments.Refused(untiered));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(ordinary));
        Assert.Equal([RowReason.PassedByRef], UsesFragments.Refused(byRef));
        Assert.Equal([RowReason.PassedByRef], UsesFragments.Refused(filled));
        Assert.Equal(["p", "p"], new[] { untiered, byRef }.Select(refused => Assert.IsType<Parameter>(ReportFactFragments.Subject(refused)).Name));
        Assert.Empty(UsesFragments.Uses([.. untiered, .. ordinary, .. byRef, .. filled]));
    }

    [Fact]
    public void ARefusedArgumentCarriesTheBoundTypeOfItsParameterAfterAValuePack()
    {
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var pack = new Parameter("items", u.Top) { IsFlattened = true };
        var parameter = new Parameter("destination", open);
        var method = u.Static("Take", u.F.Int32, pack, parameter);
        var item = HandBuiltModel.Literal(u.F.Int32, 1L);
        var value = UsesFragments.Ref(e);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []),
            [item, item, value], u.F.Int32, method, [u.Top, u.F.Engine]);
        var row = Assert.Single(u.At(call).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.Shared, row.Reason);
        Assert.Same(value, row.At);
        Assert.Same(parameter, row.Subject);
        Assert.Same(parameter.Type, row.TargetType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABareRefusalCarriesTheHolderOfTheArgument(bool slot)
    {
        var holder = slot ? Holder.BorrowedRef : Holder.Frozen;
        var lease = u.Local("lease", u.F.Engine, holder);
        var method = u.Method(null, "Take", u.F.Int32, ThisTier.None, Foreign, UsesFragments.Taking("ref", u.F.Engine));
        var call = UsesFragments.Call(method, null, UsesFragments.Ref(lease));
        var row = Assert.Single(u.At(call).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.PassedByRef, row.Reason);
        Assert.Equal(holder, row.Holder);
    }

    [Theory]
    [InlineData("owned", true, "MIST0509", "owned field")]
    [InlineData("borrowed", true, "MIST0509", "owned field")]
    [InlineData("frozen", true, "MIST0623", "the owning field 'holder.Inner' reached through a frozen lease")]
    [InlineData("readonly ref", true, "MIST0623", "the owning field 'holder.Inner' reached through a readonly ref lease")]
    [InlineData("frozen", false, "MIST0623", "the frozen lease 'holder'")]
    [InlineData("readonly ref", false, "MIST0623", "the readonly ref lease 'holder'")]
    public void AClrBareRefRefusalNamesTheFieldOrBindingAtItsHolderTier(string tier, bool field, string number, string phrase)
    {
        var held = tier switch
        {
            "borrowed" => Holder.Borrowed,
            "frozen" => Holder.Frozen,
            "readonly ref" => Holder.ReadonlyRef,
            _ => Holder.Owner,
        };
        var holder = UsesFragments.Ref(u.Local("holder", field ? u.Gauge : u.F.Engine, held));
        Expression value = field ? OwnedSlotFragments.Access(holder, u.Inner) : holder;
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var parameter = new Parameter("target", open, LendFragments.Tier("ref"));
        var pin = u.Method(null, "ClrPin", u.F.Int32, ThisTier.None, Foreign, parameter);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), pin),
            [value], u.F.Int32, pin, [value.Type])
        {
            WrittenRef = [true],
        };
        var row = Assert.Single(u.At(call).SelectMany(made => made.Refused));

        Assert.Equal(RowReason.PassedByRef, row.Reason);
        Assert.Equal(held, row.Holder);

        var found = ReportFragments.Single(row, u.View(call));

        Assert.Equal(number, found.Descriptor.Number.Value);
        Assert.Same(value.Node, found.At);
        string[] expected = number == "MIST0509" ? [phrase, "holder.Inner", "target"] : [phrase, "target"];
        Assert.Equal(expected, ReportFragments.Args(found));
    }

    [Fact]
    public void ASlotBorrowOfATemporaryOrOfThisNamesNoOwningSlot()
    {
        var engines = u.Static("Swap", u.F.Int32, UsesFragments.Taking("borrowed ref", u.F.Engine));
        var gauges = u.Static("Swap", u.F.Int32, UsesFragments.Taking("borrowed ref", u.Gauge));

        var temporary = u.At(UsesFragments.Call(engines, null, UsesFragments.New(u.F.Engine, null, [])));
        var self = u.At(UsesFragments.Call(gauges, null, new ThisExpression(HandBuiltModel.Node(), u.Gauge)));

        Assert.Equal([RowReason.NotAnOwningSlot], UsesFragments.Refused(temporary));
        Assert.Equal([RowReason.NotAnOwningSlot], UsesFragments.Refused(self));
        Assert.Same(engines.ParametersList[0], ReportFactFragments.Subject(temporary));
    }

    [Fact]
    public void AnOwnedValuePassedToDotNetIsMovedAndOneThatMustBeDroppedIsRefused()
    {
        var sink = u.Method(null, "Sink", u.F.Int32, ThisTier.None, Foreign, new Parameter("p", u.Top));

        var moved = u.At(UsesFragments.Call(sink, null, UsesFragments.Ref(e)));
        var owed = u.At(UsesFragments.Call(sink, null, UsesFragments.Ref(u.Local("k", u.F.Ticket))));

        Assert.Equal(["e:Move"], UsesFragments.Uses(moved));
        Assert.Empty(UsesFragments.Refused(moved));
        Assert.Equal([RowReason.ObligationPassedToClr], UsesFragments.Refused(owed));
        Assert.Equal(new Passed(sink, sink.ParametersList[0]), ReportFactFragments.Subject(owed));
        Assert.Empty(UsesFragments.Uses(owed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACoalescingArgumentCarriesItsResultTypeForTheDotNetRefusal(bool widened)
    {
        var ticket = u.F.Ticket;
        var optional = new UnionType([ticket, u.F.Model.Type("Void")]);
        var left = UsesFragments.Ref(u.Local("maybeTicket", optional));
        var right = UsesFragments.Ref(u.Local("spareTicket", ticket));
        var coalesce = new CoalesceExpression(HandBuiltModel.Node(), left, right, ticket);
        var parameter = new Parameter("record", widened ? u.Top : ticket);
        var import = u.Method(null, "Import", u.F.Int32, ThisTier.None, Foreign, parameter);
        var argument = widened ? (Expression)new ImplicitConversionExpression(HandBuiltModel.Node(), coalesce, u.Top, []) : coalesce;
        var calls = u.At(UsesFragments.Call(import, null, argument));
        var row = Assert.Single(calls.SelectMany(call => call.Refused));

        Assert.Equal(new RowRefusal(RowReason.ObligationPassedToClr, argument, new Passed(import, parameter)), row);
        Assert.Empty(UsesFragments.Uses(calls));
        Assert.Same(ticket, row.ValueType);
        Assert.Null(row.ValueName);
    }

    [Fact]
    public void ASwitchWhoseResultTypeHidesTheObligationCarriesTheTypeOfAnObligatedAlternative()
    {
        u.F.Ticket.BaseType = u.F.Engine;
        var ticket = UsesFragments.Ref(u.Local("ticket", u.F.Ticket));
        var widened = new ImplicitConversionExpression(HandBuiltModel.Node(), ticket, u.F.Engine, []);
        var argument = PatternFragments.Switch(UsesFragments.Ref(g), u.F.Engine, PatternFragments.Arm(PatternFragments.Any(u.Gauge), widened));
        var parameter = new Parameter("record", u.F.Engine);
        var import = u.Method(null, "Import", u.F.Int32, ThisTier.None, Foreign, parameter);
        var row = Assert.Single(u.At(UsesFragments.Call(import, null, argument)).SelectMany(call => call.Refused));

        Assert.Equal(new RowRefusal(RowReason.ObligationPassedToClr, argument, new Passed(import, parameter)), row);
        Assert.Same(u.F.Ticket, row.ValueType);
        Assert.Equal("a value selected by this expression", row.ValueRole);
    }

    [Fact]
    public void AMemberThatStatesNoLevelIsNotCalledOnAnOwnedValueAndAnOwnedResultOfDotNetIsUnproven()
    {
        var text = u.Method(u.Gauge, "ToText", u.F.Int32, ThisTier.None, new MemberModifiers { IsClrProjected = true });
        var plain = u.Method(u.Gauge, "Plain", u.F.Int32, ThisTier.None);
        var make = u.Method(null, "Make", u.F.Engine, ThisTier.None, Foreign);

        Assert.Equal([RowReason.ClrMemberOnOwnedValue], UsesFragments.Refused(u.At(UsesFragments.Call(text, UsesFragments.Ref(g)))));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(u.At(UsesFragments.Call(plain, UsesFragments.Ref(g)))));
        Assert.Equal([RowReason.ClrResultUnproven], UsesFragments.Refused(u.At(UsesFragments.Call(make, null))));
        Assert.Equal([text, plain, make], new[] { UsesFragments.Call(text, UsesFragments.Ref(g)), UsesFragments.Call(plain, UsesFragments.Ref(g)), UsesFragments.Call(make, null) }.Select(call => ReportFactFragments.Subject(u.At(call))));
    }

    [Fact]
    public void ACallThatYieldsAnOwnedValueStartsATemporaryAtItsOwnNode()
    {
        var make = UsesFragments.Call(u.Static("Make", u.F.Engine), null);
        var count = UsesFragments.Call(u.Static("Count", u.F.Int32), null);

        Assert.Equal("Temporary tmp", u.Stood(make));
        Assert.Equal(new Place(make), Assert.Single(Assert.Single(u.At(make)).Starts));
        Assert.Equal("Copy", u.Stood(count));
        Assert.Empty(Assert.Single(u.At(count)).Starts);
    }

    [Fact]
    public void WhatACallYieldsIsStartedByTheMembersOwnCallAndNotByOneItsOperandLeft()
    {
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Borrowed)));
        var wrap = UsesFragments.Call(u.Static("Wrap", u.F.Engine, UsesFragments.Taking("owned", u.F.Engine)), null, clone);

        var calls = u.At(wrap);

        Assert.Equal(2, calls.Length);
        Assert.Equal(new Place(clone), Assert.Single(calls[0].Starts));
        Assert.Equal(new Place(wrap), Assert.Single(calls[1].Starts));
    }

    [Fact]
    public void AGetterIsACallOnItsReceiverAtTheGettersLevelWhetherOrNotItIsConditional()
    {
        var level = u.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var worn = u.Property(u.Gauge, "Worn", u.F.Int32, ThisTier.Borrowed);
        var read = UsesFragments.Get(UsesFragments.Ref(g), level);

        Assert.Equal("Copy", u.Stood(read));
        Assert.Equal(["g:LiveView"], UsesFragments.Uses(u.At(read)));
        Assert.Equal(["g:LiveView"], UsesFragments.Uses(u.At(UsesFragments.Get(UsesFragments.Ref(g), level, isConditional: true))));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(UsesFragments.Get(UsesFragments.Ref(g), worn))));
        Assert.Equal(["this:LiveView"], UsesFragments.Uses(u.At(new PropertyReferenceExpression(HandBuiltModel.Node(), level))));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(u.At(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), worn, "GaugeExtensions", u.F.Int32))));
    }

    [Fact]
    public void ACallWithNoReceiverWrittenIsMadeOnThisAtTheLevelOfWhatItCalls()
    {
        var helper = new Method("Helper", u.F.Int32, [], default);
        var plain = new Method("Plain", u.F.Int32, [], default);
        u.Signs(helper, ThisTier.Frozen);

        Assert.Equal(["this:Borrow"], UsesFragments.Uses(u.At(UsesFragments.Call(u.Method(u.Gauge, "Tune", u.F.Int32, ThisTier.Borrowed), null))));
        Assert.Empty(UsesFragments.Uses(u.At(UsesFragments.Call(u.Method(u.F.Counter, "Next", u.F.Int32, ThisTier.Borrowed), null))));
        Assert.Empty(UsesFragments.Uses(u.At(UsesFragments.Call(u.Static("Zero", u.F.Int32), null))));
        Assert.Equal(["this:Freeze"], UsesFragments.Uses(u.At(UsesFragments.Call(helper, null))));
        Assert.Empty(UsesFragments.Uses(u.At(UsesFragments.Call(plain, null))));
    }

    [Fact]
    public void AnIndexerIsACallAndAnIndexFromTheEndCallsCountBeforeIt()
    {
        var indexer = u.Indexer(u.Gauge, ThisTier.Borrowed);
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var slice = u.Method(u.Gauge, "Slice", u.F.Int32, ThisTier.Frozen, default, new Parameter("range", u.F.Int32));
        IndexExpression index()
        {
            return new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32);
        }

        var forward = u.At(new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Indexer = indexer });
        var fromEnd = u.At(new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Int32)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, u.F.Int32, count),
        });
        var range = u.At(new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), HandBuiltModel.Literal(u.F.Int32, 0L), u.F.Int32) { Slice = new CountedSlice(count, null, slice) });

        Assert.Equal(["g:Borrow"], UsesFragments.Uses(Assert.Single(forward)));
        Assert.Equal([["g:LiveView"], ["g:Borrow"]], fromEnd.Select(UsesFragments.Uses));
        Assert.Equal([["g:LiveView"], ["g:Freeze"]], range.Select(UsesFragments.Uses));
        Assert.Empty(u.At(index()));
    }

    [Fact]
    public void AnIndexerTakesItsIndexByTheTierOfItsParameter()
    {
        var keyed = u.Indexer(u.Gauge, ThisTier.Borrowed, UsesFragments.Taking("frozen", u.F.Engine));
        var index = new IndexExpression(HandBuiltModel.Node(), UsesFragments.Ref(g), UsesFragments.Ref(e), u.F.Int32) { Indexer = keyed };

        Assert.Equal(["g:Borrow", "e:Freeze"], UsesFragments.Uses(Assert.Single(u.At(index))));
    }

    [Fact]
    public void TheCountAndTheMemberAfterItAreCalledOnOneReceiverWhateverNodeAsks()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var indexer = u.Indexer(u.Gauge, ThisTier.Borrowed);
        var slice = u.Method(u.Gauge, "Slice", u.F.Engine, ThisTier.Frozen, default, new Parameter("range", u.F.Int32));
        var pattern = UsesFragments.Ref(g);
        var scrutinee = new UsesTable.CallReceiver(Stands.Of(new Place(g)), pattern, u.Gauge);
        var view = u.View(pattern);

        var read = UsesTable.Counted(scrutinee, count, indexer, [], pattern, view);
        var sliced = UsesTable.Counted(scrutinee, count, slice, [], pattern, view, new UsesTable.CallResult(pattern, u.F.Engine));

        Assert.Equal([["g:LiveView"], ["g:Borrow"]], read.Select(UsesFragments.Uses));
        Assert.Equal([["g:LiveView"], ["g:Freeze"]], sliced.Select(UsesFragments.Uses));
        Assert.Equal(new Place(pattern), Assert.Single(sliced[1].Starts));
        Assert.Equal(["g:Borrow"], UsesFragments.Uses(Assert.Single(UsesTable.Counted(scrutinee, null, indexer, [], pattern, view))));
    }

    [Fact]
    public void WhatTheReceiverLeftToItsTakerRunsOnceBeforeTheCountAndNotAgainBeforeTheMember()
    {
        var count = u.Property(u.Gauge, "Count", u.F.Int32, ThisTier.ReadonlyRef);
        var left = Call.Of(new Use(new Place(e), Holder.Owner, UseAction.LiveView, "e.Clone()"));
        var at = UsesFragments.Ref(g);
        var receiver = new UsesTable.CallReceiver(Stands.Of(new Place(g)) with { First = [left] }, at, u.Gauge);

        var calls = UsesTable.Counted(receiver, count, u.Indexer(u.Gauge, ThisTier.Borrowed), [], at, u.View(at));

        Assert.Equal([["e:LiveView"], ["g:LiveView"], ["g:Borrow"]], calls.Select(UsesFragments.Uses));
    }

    [Fact]
    public void AStructHeldInAFieldIsCalledInPlace()
    {
        Expression stats()
        {
            return OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Stats);
        }

        var bump = UsesFragments.Call(u.Method(u.Meter, "Bump", u.F.Int32, ThisTier.Borrowed), stats());
        var peek = UsesFragments.Call(u.Method(u.Meter, "Peek", u.F.Int32, ThisTier.ReadonlyRef), stats());
        var pinned = UsesFragments.Call(u.Method(u.Meter, "Pin", u.F.Int32, ThisTier.Borrowed, new MemberModifiers { IsRef = true }), stats());
        var kept = u.Method(u.Meter, "Total", u.F.Int32, ThisTier.Borrowed);
        u.Signs(kept, ThisTier.Borrowed, keepsReadonly: true);

        Assert.Equal(["g.Stats:Write"], UsesFragments.Uses(u.At(bump)));
        Assert.Empty(u.At(((MemberAccessExpression)bump.Receiver).Receiver, bump));
        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(peek)));
        Assert.Equal(["g.Stats:Read"], UsesFragments.Uses(u.At(UsesFragments.Call(kept, stats()))));
        var refused = u.At(pinned);

        Assert.Equal([RowReason.RefResultOutlivesFieldGrant], UsesFragments.Refused(refused));
        Assert.Same(pinned.Method, ReportFactFragments.Subject(refused));
    }

    [Fact]
    public void ACopyableFieldThatIsNoStructIsReadWhereItIsReachedAndTheMemberCalledOnItUsesNothing()
    {
        var label = OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Label);
        var trim = UsesFragments.Call(u.Method(u.Text, "Trim", u.F.Int32, ThisTier.None), label);
        var take = UsesFragments.Call(u.Static("Take", u.F.Int32, UsesFragments.Taking("owned", u.Gauge)), null, UsesFragments.Ref(g));
        var append = u.Method(u.Text, "Append", u.F.Int32, ThisTier.None, default, new Parameter("n", u.F.Int32));

        Assert.Equal(["g.Label:Read"], UsesFragments.Uses(u.At(label, trim)));
        Assert.Empty(UsesFragments.Uses(u.At(trim)));
        Assert.Empty(u.Walk(UsesFragments.Call(append, OwnedSlotFragments.Access(UsesFragments.Ref(g), u.Label), take)));
    }

    [Fact]
    public void ACopyableFieldPassedByReferenceIsLentWhereItLives()
    {
        InvocationExpression passing(string tier, MemberModifiers modifiers)
        {
            return UsesFragments.Call(u.Method(u.Gauge, "Bump", u.F.Int32, ThisTier.None, modifiers, UsesFragments.Taking(tier, u.F.Int32)), null, OwnedSlotFragments.Access(UsesFragments.Ref(g), u.V));
        }

        var isStatic = new MemberModifiers { IsStatic = true };
        var byRef = passing("ref", isStatic);
        var byValue = passing("", isStatic);

        Assert.Equal(["g.V:Borrow"], UsesFragments.Uses(u.At(byRef)));
        Assert.Empty(u.At(byRef.Arguments[0], byRef));
        Assert.Equal(["g.V:LiveView"], UsesFragments.Uses(u.At(passing("readonly ref", isStatic))));
        Assert.Empty(UsesFragments.Uses(u.At(byValue)));
        Assert.Equal(["g.V:Read"], UsesFragments.Uses(u.At(byValue.Arguments[0], byValue)));
        var returningRef = passing("ref", isStatic with { IsRef = true });
        var refused = u.At(returningRef);

        Assert.Equal([RowReason.RefResultOutlivesFieldGrant], UsesFragments.Refused(refused));
        Assert.Same(returningRef.Method, ReportFactFragments.Subject(refused));
    }

    [Fact]
    public void AConstructionIsCalledWhenItIsEvaluatedOrBeforeItsEntriesWhenItHasThem()
    {
        var constructor = new Constructor("Gauge", u.Gauge, [UsesFragments.Taking("owned", u.F.Engine)], default) { DeclaringType = u.Gauge };
        var bare = UsesFragments.New(u.Gauge, constructor, [UsesFragments.Ref(e)]);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "V", HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Int32, member: new FieldResult(u.V, u.Gauge, []));
        var filled = UsesFragments.New(u.Gauge, constructor, [UsesFragments.Ref(e)], entry);

        var made = Assert.Single(u.At(bare));

        Assert.Equal("Temporary tmp", u.Stood(bare));
        Assert.Equal(["e:Move"], UsesFragments.Uses(made));
        Assert.Equal(new Place(bare), Assert.Single(made.Starts));
        Assert.Empty(u.At(bare, kind: FlowStepKind.Run));
        Assert.Equal(["e:Move"], UsesFragments.Uses(u.At(filled, kind: FlowStepKind.Run)));
        Assert.Empty(u.At(filled));
    }

    [Fact]
    public void AnInitializerEntryIsAnAssignmentToThatMemberOfTheNewValue()
    {
        var level = u.Property(u.Gauge, "Level", u.F.Int32, ThisTier.ReadonlyRef);
        var add = u.Method(u.Gauge, "Add", u.F.Int32, ThisTier.Borrowed, default, UsesFragments.Taking("owned", u.F.Engine));
        var owned = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Inner", UsesFragments.Ref(e), u.F.Engine, member: new FieldResult(u.Inner, u.Gauge, []));
        var copyable = new ObjectInitializerAssignment(HandBuiltModel.Node(), "V", HandBuiltModel.Literal(u.F.Int32, 1L), u.F.Int32, member: new FieldResult(u.V, u.Gauge, []));
        var shared = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Seen", UsesFragments.Ref(e), u.Top, member: new FieldResult(u.Seen, u.Gauge, []));
        var set = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Level", HandBuiltModel.Literal(u.F.Int32, 3L), u.F.Int32, member: new PropertyResult(level, u.Gauge, []));
        var added = new ObjectInitializerAssignment(HandBuiltModel.Node(), null, UsesFragments.Ref(e), u.F.Engine, add);
        var made = UsesFragments.New(u.Gauge, null, [], owned, copyable, shared, set, added);

        Assert.Equal("Nothing", u.Stood(owned, made));
        Assert.Equal(["e:Move", "tmp.Inner:Replace"], UsesFragments.Uses(u.At(owned, made)));
        Assert.Equal(["tmp.V:Write"], UsesFragments.Uses(u.At(copyable, made)));
        Assert.Equal([RowReason.Shared], UsesFragments.Refused(u.At(shared, made)));
        Assert.Same(u.Seen, ReportFactFragments.Subject(u.At(shared, made)));
        Assert.Equal(["tmp:Borrow"], UsesFragments.Uses(u.At(set, made)));
        Assert.Equal(["tmp:Borrow", "e:Move"], UsesFragments.Uses(u.At(added, made)));
    }

    [Fact]
    public void AnInitializerEntryOverAProjectedElementStoresIntoThePlaceEveryAccessOfItNames()
    {
        var items = OwnedSlotFragments.Hold(u.Gauge, "Items", u.Top);
        var element = new Field("Items1", u.F.Engine, items.Ownership, items.Modifiers) { StorageSource = items, StorageElementIndex = 0 };
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Items1", UsesFragments.Ref(e), u.F.Engine, member: new FieldResult(element, u.Gauge, []));

        Assert.Equal(["e:Move", "tmp.Items.0:Replace"], UsesFragments.Uses(u.At(entry, UsesFragments.New(u.Gauge, null, [], entry))));
    }

    [Fact]
    public void AnInitializerEntryRunsTheCloneItsValueInsertsBeforeItStores()
    {
        var clone = new CloneExpression(HandBuiltModel.Node(), UsesFragments.Ref(u.Local("b", u.F.Engine, Holder.Borrowed)));
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Inner", clone, u.F.Engine, member: new FieldResult(u.Inner, u.Gauge, []));

        Assert.Equal([["b:LiveView"], ["tmp:Move", "tmp.Inner:Replace"]], u.At(entry, UsesFragments.New(u.Gauge, null, [], entry)).Select(UsesFragments.Uses));
    }

    [Fact]
    public void ADeclaredOperatorIsACallOfItsOperandsAndABuiltInComparisonReadsThem()
    {
        var a = u.Local("a", u.F.Engine);
        var b = u.Local("b", u.F.Engine);
        var plus = new Operator(OperatorKind.Plus, u.F.Int32, [UsesFragments.Taking("frozen", u.F.Engine), UsesFragments.Taking("borrowed", u.F.Engine)], new MemberModifiers { IsStatic = true }) { DeclaringType = u.F.Engine };
        var minus = new Operator(OperatorKind.Minus, u.F.Int32, [UsesFragments.Taking("borrowed", u.F.Engine)], new MemberModifiers { IsStatic = true }) { DeclaringType = u.F.Engine };
        var one = HandBuiltModel.Literal(u.F.Int32, 1L);

        var declared = new BinaryExpression(HandBuiltModel.Node(), UsesFragments.Ref(a), BinaryOperatorKind.Add, UsesFragments.Ref(b), u.F.Int32) { Operator = plus };
        var compared = new BinaryExpression(HandBuiltModel.Node(), UsesFragments.Ref(a), BinaryOperatorKind.Equal, UsesFragments.Ref(b), u.F.Int32);
        var differs = new BinaryExpression(HandBuiltModel.Node(), UsesFragments.Ref(a), BinaryOperatorKind.NotEqual, UsesFragments.Ref(b), u.F.Int32);
        var negated = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, UsesFragments.Ref(a), u.F.Int32) { Operator = minus };

        Assert.Equal(["a:Freeze", "b:Borrow"], UsesFragments.Uses(u.At(declared)));
        Assert.Equal(["a:Read", "b:Read"], UsesFragments.Uses(u.At(compared)));
        Assert.Equal(["a:Read", "b:Read"], UsesFragments.Uses(u.At(differs)));
        Assert.Equal(["a:Borrow"], UsesFragments.Uses(u.At(negated)));
        Assert.Empty(u.At(new BinaryExpression(HandBuiltModel.Node(), one, BinaryOperatorKind.Add, one, u.F.Int32)));
        Assert.Empty(u.At(new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, one, u.F.Int32)));
    }
}