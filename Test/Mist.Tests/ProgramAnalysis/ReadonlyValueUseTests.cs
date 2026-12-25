using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyValueUseTests
{
    private readonly HandlingFragments f = new();

    [Theory]
    [InlineData("passed to a method that changes it", "MIST0711")]
    [InlineData("passed on to a method that changes it", "MIST0711")]
    [InlineData("passed to a method that stores it", "MIST0711")]
    [InlineData("passed to a function value", "MIST0711")]
    [InlineData("second name", "MIST0710")]
    [InlineData("second name, field written", "MIST0710")]
    [InlineData("second name, pack filled", "MIST0710")]
    [InlineData("returned by a method", "MIST0710")]
    [InlineData("array", "MIST0710")]
    [InlineData("tuple", "MIST0710")]
    [InlineData("switch arm", "MIST0710")]
    [InlineData("pattern", "MIST0710")]
    [InlineData("static field", "MIST0712")]
    [InlineData("field of another object", "MIST0712")]
    [InlineData("field of another object, through its method", "MIST0711")]
    [InlineData("object initializer", "MIST0710")]
    [InlineData("constructor", "MIST0710")]
    [InlineData("struct constructor", "MIST0710")]
    [InlineData("struct method", "MIST0710")]
    [InlineData("struct field", "MIST0710")]
    [InlineData("member that wraps its own object", "MIST0710")]
    public void ReadonlyValueUnderAnotherNameKeepsTheRule(string shape, string expected)
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => Body(shape, box)));

        Assert.Equal(expected, refusal.Number.Value);
        Assert.Contains("readonly parameter 'p0'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("passed to a method that changes it")]
    [InlineData("passed on to a method that changes it")]
    [InlineData("passed to a method that stores it")]
    [InlineData("passed to a function value")]
    [InlineData("second name")]
    [InlineData("second name, field written")]
    [InlineData("second name, pack filled")]
    [InlineData("returned by a method")]
    [InlineData("array")]
    [InlineData("tuple")]
    [InlineData("switch arm")]
    [InlineData("pattern")]
    [InlineData("static field")]
    [InlineData("field of another object")]
    [InlineData("field of another object, through its method")]
    [InlineData("object initializer")]
    [InlineData("constructor")]
    [InlineData("struct constructor")]
    [InlineData("struct method")]
    [InlineData("struct field")]
    [InlineData("member that wraps its own object")]
    public void OrdinaryParameterIsFree(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Body(shape, box), isReadonly: false));
    }

    [Fact]
    public void ReachedValueIsReadonly()
    {
        var held = Named("held", f.Box);

        var refusal = Assert.Single(f.Refusals(f.Holder, holder => [Let(held, Field(holder, f.Kept)), Do(f.Clearing(Use(held)))]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void ReadonlyLocalCountsLikeAParameter()
    {
        var box = Named("box", f.Box, isReadonly: true);

        var refusal = Assert.Single(f.Refusals(f.Int32, _ => [Let(box, New(f.Box)), Do(Calling(f.Wipe, Use(box)))]));

        Assert.Equal("MIST0711", refusal.Number.Value);
        Assert.Contains("readonly local variable 'box'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadonlyValueMayBeReadPassedToReadersAndReturned()
    {
        var other = Named("other", f.Box);
        var items = Named("items", f.Int32);

        Assert.Empty(f.Refusals(f.Box, box =>
        [
            Do(Calling(f.Show, box)),
            Let(other, box),
            Let(items, Field(Use(other), f.Items)),
            Do(Calling(f.Show, Calling(f.Same, Use(other)))),
        ]));
    }

    [Fact]
    public void CopyOfAStructIsFree()
    {
        var other = Named("other", f.Pair);

        Assert.Empty(f.Refusals(f.Pair, pair => [Let(other, pair), Set(Field(Use(other), f.A), f.Number(5))]));
    }

    [Fact]
    public void ObjectBuiltAroundAReadonlyValueMayBeReadAndAStructMayMoveOn()
    {
        var holder = Named("holder", f.Holder);
        var slot = Named("slot", f.Slot);

        Assert.Empty(f.Refusals(f.Box, box =>
        [
            Let(holder, New(f.BuildHolder, box)),
            Do(Calling(f.Show, Field(Use(holder), f.Kept))),
            Let(slot, New(f.BuildSlot, box)),
            Set(Field(Use(slot), f.At), f.Number(1)),
            Do(On(Use(slot), f.Step)),
            Do(Calling(f.Show, Field(Use(slot), f.Held))),
        ]));
    }

    [Fact]
    public void ReadonlyParameterAStructStoresIsFollowedIntoTheCallersOwnStruct()
    {
        var slot = Named("slot", f.Slot);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
            [Let(slot, New(f.BuildSlot, New(f.Box))), Do(On(Use(slot), f.Accept, box)), Do(On(Use(slot), f.Step)), Do(f.Clearing(Field(Use(slot), f.Held)))]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadonlyParameterAStructStoresIsNotKeptInAStructTheCallerDoesNotOwn(bool isReadonly)
    {
        var shelf = Named("shelf", f.Shelf);

        var refusals = f.Refusals(f.Box, box => [Let(shelf, New(f.Shelf)), Do(On(Field(Use(shelf), f.Own), f.Accept, box))], isReadonly);

        Assert.Equal(isReadonly ? ["MIST0711"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    [Fact]
    public void MemberMayNotPassItsReadonlyParameterOnToAStructItsObjectHolds()
    {
        _ = f.Define(f.Shelf, "Fill", f.Void, isStatic: false, [f.Box], p => [Do(On(Static(f.Own), f.Accept, p[0]))], isReadonly: true);

        Assert.Equal("MIST0711", Assert.Single(f.Analyze()).Number.Value);
    }

    [Fact]
    public void GetterThatStoresItsArgumentIsFollowed()
    {
        var index = new Parameter("index", f.Box, new ParameterModifier(IsReadonly: true, IsRef: false, OwnershipKind.Unrestricted));
        var getter = new PropertyAccessor { Body = Block(Set(Static(f.Held), Use(new LocalVariable("index", f.Box) { Parameter = index })), Give(f.Number(1))) };
        var indexer = new Indexer(f.Int32, [index], DeclarationFragments.Public) { DeclaringType = f.Slot, Getter = getter };
        var slot = Named("slot", f.Slot);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(slot, New(f.BuildSlot, New(f.Box))),
            Do(new IndexExpression(Node(), Use(slot), box, f.Int32) { Indexer = indexer }),
            Do(f.Clearing(Field(Use(slot), f.Held))),
        ]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Theory]
    [InlineData(true, "MIST0710")]
    [InlineData(false, "MIST0711")]
    public void RefLocalStandsForEveryLocationItIsBoundTo(bool isOwn, string expected)
    {
        var one = Named("one", f.Slot);
        var two = Named("two", f.Slot);
        var shelf = Named("shelf", f.Shelf);
        var alias = Named("alias", f.Slot, isRef: true);
        var first = isOwn ? Use(one) : Field(Use(shelf), f.Own);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(shelf, New(f.Shelf)),
            Let(one, New(f.BuildSlot, New(f.Box))),
            Let(two, New(f.BuildSlot, New(f.Box))),
            Let(alias, first),
            new IfStatement(f.Number(1), Block(new RefRebindStatement(Node(), Use(alias), Use(two))), null),
            Do(On(Use(alias), f.Accept, box)),
            Do(f.Clearing(Field(Use(one), f.Held))),
        ]));

        Assert.Equal(expected, refusal.Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MemberMayStoreItsReadonlyParameterInItsInstanceOnlyWhileBuildingIt(bool builds)
    {
        Statement[] store(IReadOnlyList<Expression> p)
        {
            return [Set(Static(f.Kept), p[0])];
        }

        _ = builds
            ? f.Building(f.Holder, [f.Box], store, isReadonly: true)
            : f.Define(f.Holder, "Take", f.Void, isStatic: false, [f.Box], store, isReadonly: true);

        Assert.Equal(builds ? [] : ["MIST0712"], f.Analyze().Select(refusal => refusal.Number.Value));
    }

    [Fact]
    public void ConstructorThatChangesWhatItStoresIsRefused()
    {
        var wrecks = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), Do(f.Clearing(Static(f.Kept)))]);

        var refusal = Assert.Single(f.Refusals(f.Box, box => [Do(New(wrecks, box))]));

        Assert.Equal("MIST0711", refusal.Number.Value);
    }

    [Theory]
    [InlineData("changes another field", false)]
    [InlineData("changes another field through another method", false)]
    [InlineData("changes another field a method links to a third", false)]
    [InlineData("changes the field", true)]
    [InlineData("changes the field through another method", true)]
    [InlineData("changes the field through a property", true)]
    [InlineData("changes the field through a local", true)]
    [InlineData("changes a field the constructor links to it", true)]
    [InlineData("changes a field a method links to it", true)]
    [InlineData("changes a field a method links to it through a reference", true)]
    [InlineData("changes a field a method links to the whole object", true)]
    [InlineData("changes a field linked to it where the store is not followed", true)]
    public void ConstructorMayCallAMethodThatChangesOnlyWhatOtherFieldsHold(string shape, bool refused)
    {
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var third = OwnedSlotFragments.Hold(f.Holder, "Third", f.Box);
        var local = Named("local", f.Box);
        var alias = Named("alias", f.Box, isRef: true);
        var kept = new Property("Via", f.Box, DeclarationFragments.Public) { DeclaringType = f.Holder, Getter = new PropertyAccessor { Body = Block(Give(Static(f.Kept))) } };
        var whole = f.Define(f.Host, "Within", f.Box, isStatic: true, [f.Holder], p => [Give(Field(p[0], f.Kept))]);

        Statement[] visit = shape switch
        {
            "changes another field" or "changes another field through another method" or "changes a field the constructor links to it"
                or "changes a field linked to it where the store is not followed" => [Do(f.Clearing(Static(other)))],
            "changes another field a method links to a third" => [Set(Static(other), Static(third)), Do(f.Clearing(Static(other)))],
            "changes the field" or "changes the field through another method" => [Do(f.Clearing(Static(f.Kept)))],
            "changes the field through a property" => [Do(f.Clearing(new PropertyReferenceExpression(Node(), kept)))],
            "changes the field through a local" => [Let(local, Static(f.Kept)), Do(f.Clearing(Use(local)))],
            "changes a field a method links to it" => [Set(Static(other), Static(f.Kept)), Do(f.Clearing(Static(other)))],
            "changes a field a method links to it through a reference" => [Let(alias, Static(other)), Set(Use(alias), Static(f.Kept)), Do(f.Clearing(Static(other)))],
            "changes a field a method links to the whole object" => [Set(Static(other), Calling(whole, new ThisExpression(Node(), f.Holder))), Do(f.Clearing(Static(other)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        var changes = f.Define(f.Holder, "Visit", f.Void, isStatic: false, [], _ => visit);
        var called = shape.EndsWith("another method", StringComparison.Ordinal) ? f.Define(f.Holder, "Outer", f.Void, isStatic: false, [], _ => [Do(OnThis(changes))]) : changes;

        var link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(third), Static(f.Kept))]);
        var me = Named("me", f.Holder);
        Statement[] before = shape switch
        {
            "changes a field the constructor links to it" => [Set(Static(other), Static(f.Kept))],
            "changes a field linked to it where the store is not followed" => [Do(OnThis(link)), Let(me, New(f.Holder)), Set(Field(Use(me), other), Static(third))],
            _ => [],
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), .. before, Do(OnThis(called))], isReadonly: true);
        string[] stored = shape == "changes a field linked to it where the store is not followed" ? ["MIST0712"] : [];

        Assert.Equal(refused ? ["MIST0710", .. stored] : [], f.Analyze().Select(refusal => refusal.Number.Value).Order());
    }

    [Theory]
    [InlineData("method group", false)]
    [InlineData("method group", true)]
    [InlineData("method group taken by another method", false)]
    [InlineData("method group taken by another method", true)]
    [InlineData("property pattern", false)]
    [InlineData("property pattern", true)]
    [InlineData("list pattern", false)]
    [InlineData("list pattern", true)]
    [InlineData("index from the end", false)]
    [InlineData("index from the end", true)]
    [InlineData("foreach", false)]
    [InlineData("foreach", true)]
    [InlineData("foreach with an enumerator that keeps the object", true)]
    public void ConstructorKnowsWhatAMethodLinksWhereNoCallIsWritten(string shape, bool links)
    {
        var truth = OwnedSlotFragments.Class("Truth", default);
        var steps = OwnedSlotFragments.Class("Steps", default);
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var third = OwnedSlotFragments.Hold(f.Holder, "Third", f.Box);
        var owner = OwnedSlotFragments.Hold(steps, "Owner", f.Holder);
        var me = new ThisExpression(Node(), f.Holder);
        var link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(links ? f.Kept : third))]);
        var visit = f.Define(f.Holder, "Visit", f.Void, isStatic: false, [], _ => [Do(f.Clearing(Static(other)))]);
        var size = new Property("Size", f.Int32, DeclarationFragments.Public) { DeclaringType = f.Holder, Getter = new PropertyAccessor { Body = Block(Do(OnThis(link)), Give(f.Number(1))) } };
        var indexer = new Indexer(f.Int32, [new Parameter("index", f.Int32, default)], DeclarationFragments.Public) { DeclaringType = f.Holder, Getter = new PropertyAccessor { Body = Block(Give(f.Number(1))) } };
        var group = Do(new FunctionReferenceExpression(Node(), me, link, new FunctionType([], f.Void)));
        var one = new ComparisonPattern(Node(), f.Int32, ComparisonKind.Equal, f.Number(1));
        var start = f.Building(steps, [f.Holder], p => [Set(Static(owner), p[0])]);

        Statement loop(bool keeps)
        {
            return new ForEachStatement(Named("item", f.Int32), me, Block())
            {
                GetEnumerator = f.Define(f.Holder, "GetEnumerator", steps, isStatic: false, [], _ => keeps ? [Give(New(start, me))] : [Do(OnThis(link)), Give(New(steps))]),
                MoveNext = f.Define(steps, "MoveNext", truth, isStatic: false, [], _ => keeps ? [Do(On(Static(owner), link)), Give(New(truth))] : [Give(New(truth))]),
            };
        }

        var runs = shape switch
        {
            "method group" => group,
            "method group taken by another method" => Do(OnThis(f.Define(f.Holder, "Outer", f.Void, isStatic: false, [], _ => [group]))),
            "property pattern" => Do(new IsPatternExpression(Node(), me, new PropertyPattern(Node(), f.Holder, [new PropertySubpattern(Node(), "Size", one, f.Int32, new PropertyResult(size, f.Holder, []))]), truth)),
            "list pattern" => Do(new IsPatternExpression(Node(), me, new ListPattern(Node(), [new ListPatternElement(one, IsSlice: false, f.Int32)], f.Holder) { Reads = new CountedIndexer(indexer, f.Int32, size) }, truth)),
            "index from the end" => Do(new IndexExpression(Node(), me, f.Number(1), f.Int32) { FromEnd = new CountedIndexer(indexer, f.Int32, size) }),
            _ => loop(keeps: shape != "foreach"),
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), runs, Do(OnThis(visit))], isReadonly: true);

        Assert.Equal(links ? ["MIST0710"] : [], f.Analyze(steps, truth).Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData("method group", true)]
    [InlineData("method group", false)]
    [InlineData("method group with no receiver written", true)]
    [InlineData("method group taken by another method", true)]
    [InlineData("method group taken by another method", false)]
    [InlineData("property pattern", true)]
    [InlineData("property pattern", false)]
    [InlineData("property pattern in a switch", true)]
    [InlineData("list pattern", true)]
    [InlineData("list pattern", false)]
    [InlineData("index from the end", true)]
    [InlineData("index from the end", false)]
    [InlineData("foreach", true)]
    [InlineData("foreach", false)]
    public void ConstructorMayNotChangeWhatItStoredWhereNoCallIsWritten(string shape, bool refused)
    {
        var truth = OwnedSlotFragments.Class("Truth", default);
        var steps = OwnedSlotFragments.Class("Steps", default);
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var me = new ThisExpression(Node(), f.Holder);
        var changes = Block(Do(f.Clearing(Static(refused ? f.Kept : other))), Give(f.Number(1)));
        var visit = f.Define(f.Holder, "Visit", f.Int32, isStatic: false, [], _ => [.. changes.Statements]);
        var size = new Property("Size", f.Int32, DeclarationFragments.Public) { DeclaringType = f.Holder, Getter = new PropertyAccessor { Body = changes } };
        var indexer = new Indexer(f.Int32, [new Parameter("index", f.Int32, default)], DeclarationFragments.Public) { DeclaringType = f.Holder, Getter = new PropertyAccessor { Body = Block(Give(f.Number(1))) } };
        var one = new ComparisonPattern(Node(), f.Int32, ComparisonKind.Equal, f.Number(1));
        var reading = new PropertyPattern(Node(), f.Holder, [new PropertySubpattern(Node(), size.Name, one, f.Int32, new PropertyResult(size, f.Holder, []))]);

        Statement taken(Expression? receiver)
        {
            return Do(new FunctionReferenceExpression(Node(), receiver, visit, new FunctionType([], f.Int32)));
        }

        var runs = shape switch
        {
            "method group" => taken(me),
            "method group with no receiver written" => taken(null),
            "method group taken by another method" => Do(OnThis(f.Define(f.Holder, "Outer", f.Void, isStatic: false, [], _ => [taken(me)]))),
            "property pattern" => Do(new IsPatternExpression(Node(), me, reading, truth)),
            "property pattern in a switch" => Do(new SwitchExpression(Node(), me, [new SwitchArm(Node(), reading, null, f.Number(1))], f.Int32)),
            "list pattern" => Do(new IsPatternExpression(Node(), me, new ListPattern(Node(), [new ListPatternElement(one, IsSlice: false, f.Int32)], f.Holder) { Reads = new CountedIndexer(indexer, f.Int32, size) }, truth)),
            "index from the end" => Do(new IndexExpression(Node(), me, f.Number(1), f.Int32) { FromEnd = new CountedIndexer(indexer, f.Int32, size) }),
            _ => new ForEachStatement(Named("item", f.Int32), me, Block())
            {
                GetEnumerator = f.Define(f.Holder, "GetEnumerator", steps, isStatic: false, [], _ => [changes.Statements[0], Give(New(steps))]),
                MoveNext = f.Define(steps, "MoveNext", truth, isStatic: false, [], _ => [Give(New(truth))]),
            },
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), runs], isReadonly: true);

        Assert.Equal(refused ? ["MIST0710"] : [], f.Analyze(steps, truth).Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData("context a method stores", true)]
    [InlineData("context a method stores, set by another method", true)]
    [InlineData("context a method returns", true)]
    [InlineData("context a constructor stores", true)]
    [InlineData("context from outside the constructor", true)]
    [InlineData("context nothing can change", false)]
    [InlineData("context of another value", false)]
    [InlineData("drop at the end of a with block", true)]
    [InlineData("drop of a local", true)]
    [InlineData("drop of a local that holds nothing of it", false)]
    [InlineData("comparison in a list", true)]
    [InlineData("comparison in a list by another method", true)]
    [InlineData("comparison in a list that runs no code", false)]
    [InlineData("comparison of anonymous objects", true)]
    [InlineData("comparison of anonymous objects that hold nothing of it", false)]
    [InlineData("kind of node no rule names", true)]
    public void ConstructorKnowsWhatCodeItCannotFollowMayLink(string shape, bool refused)
    {
        var truth = OwnedSlotFragments.Class("Truth", default);
        var pod = OwnedSlotFragments.Class("Pod", default);
        var guard = OwnedSlotFragments.Class("Guard", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var list = new ClassType("List<>", "Standard", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsIntrinsic = true } };
        var element = new TypeParameter("T", 0, list.Scope, list);
        list.TypeParametersList.Add(element);
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var third = OwnedSlotFragments.Hold(f.Holder, "Third", f.Box);
        var count = OwnedSlotFragments.Hold(f.Holder, "Count", f.Int32);
        var inside = OwnedSlotFragments.Hold(pod, "Inside", f.Box);
        var owner = OwnedSlotFragments.Hold(guard, "Owner", f.Holder);
        var given = new LocalVariable("given", f.Box) { IsContextBound = true, IsClauseBound = true };
        var number = new LocalVariable("number", f.Int32) { IsContextBound = true, IsClauseBound = true };
        var me = new ThisExpression(Node(), f.Holder);

        var link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(f.Kept))]);
        var visit = f.Define(f.Holder, "Visit", f.Void, isStatic: false, [], _ => [Do(f.Clearing(Static(other)))]);
        var store = Taking(given, f.Define(f.Holder, "Store", f.Void, isStatic: false, [], _ => [Set(Static(other), Use(given))]));
        var tally = Taking(number, f.Define(f.Holder, "Tally", f.Void, isStatic: false, [], _ => [Set(Static(count), Use(number))]));
        var fetch = Taking(given, f.Define(f.Host, "Fetch", f.Box, isStatic: true, [], _ => [Give(Use(given))]));
        var fill = Taking(given, f.Building(pod, [], _ => [Set(Static(inside), Use(given))]));
        var within = f.Define(f.Holder, "Within", f.Void, isStatic: false, [], _ => [new WithBlockStatement(Static(f.Kept), Block(Do(OnThis(store))))]);
        var show = f.Define(f.Host, "Look", f.Int32, isStatic: true, [], _ => [Give(f.Number(1))]);
        var contains = new Method("Contains", truth, [new Parameter("item", element, new ParameterModifier(IsReadonly: true, IsRef: false, OwnershipKind.Unrestricted))],
            DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true })
        { DeclaringType = list };
        list.MethodsList.Add(contains);
        var seen = Named("seen", new ConstructedType(list, [f.Holder]));

        if(shape.StartsWith("comparison", StringComparison.Ordinal) && !shape.EndsWith("no code", StringComparison.Ordinal))
        {
            f.Holder.BaseAbstractTypes.Add(new AbstractType("IEquatable<>", "System", new Scope(null), null, null));
            _ = f.Define(f.Holder, "Equals", truth, isStatic: false, [f.Holder], _ => [Do(OnThis(link)), Give(New(truth))]);
        }

        if(shape == "drop at the end of a with block")
        {
            _ = f.Define(f.Holder, "Drop", f.Void, isStatic: false, [], _ => [Do(OnThis(link))]);
        }

        var hold = f.Building(guard, [f.Holder], p => [Set(Static(owner), p[0])]);
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => [Do(On(Static(owner), link))]);
        var has = f.Define(f.Host, "Has", truth, isStatic: true, [f.Holder], p => [Let(seen, new DefaultExpression(Node(), seen.Type)), Give(On(Use(seen), contains, p[0]))]);

        Expression wrapped(Expression value)
        {
            return new AnonymousObjectExpression(Node(), [value], new AnonymousType(["Value"], [f.Holder]));
        }

        Statement[] runs = shape switch
        {
            "context a method stores" => [new WithBlockStatement(Static(f.Kept), Block(Do(OnThis(store))))],
            "context a method stores, set by another method" => [Do(OnThis(within))],
            "context a method returns" => [new WithBlockStatement(Static(f.Kept), Block(Set(Static(other), Calling(fetch))))],
            "context a constructor stores" => [new WithBlockStatement(Static(f.Kept), Block(Set(Static(other), Field(New(fill), inside))))],
            "context from outside the constructor" => [Do(OnThis(store))],
            "context nothing can change" => [new WithBlockStatement(f.Number(5), Block(Do(OnThis(tally))))],
            "context of another value" => [new WithBlockStatement(Static(third), Block(Do(Calling(show))))],
            "drop at the end of a with block" => [new WithBlockStatement(me, Block())],
            "drop of a local" => [Let(Named("held", guard), New(hold, me))],
            "drop of a local that holds nothing of it" => [Let(Named("held", guard), New(hold, New(f.Holder)))],
            "comparison in a list" or "comparison in a list that runs no code" => [Let(seen, new DefaultExpression(Node(), seen.Type)), Do(On(Use(seen), contains, me))],
            "comparison in a list by another method" => [Do(Calling(has, me))],
            "comparison of anonymous objects" => [Do(new BinaryExpression(Node(), wrapped(me), BinaryOperatorKind.Equal, wrapped(New(f.Holder)), truth))],
            "comparison of anonymous objects that hold nothing of it" => [Do(new BinaryExpression(Node(), wrapped(New(f.Holder)), BinaryOperatorKind.Equal, wrapped(New(f.Holder)), truth))],
            "kind of node no rule names" => [Do(new AsyncExpression(Node(), me, f.Holder, isLift: true))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), .. runs, Do(OnThis(visit))], isReadonly: true);

        Assert.Equal(refused ? ["MIST0710"] : [], f.Analyze(truth, pod, guard, list).Select(refusal => refusal.Number.Value));
    }

    [Fact]
    public void ConstructorMayChangeAFieldThatHeldTheSameBeforeTheParameterWasStored()
    {
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(f.Kept))]);

        _ = f.Building(f.Holder, [f.Box], p => [Do(OnThis(link)), Set(Static(f.Kept), p[0]), Do(f.Clearing(Static(other)))], isReadonly: true);

        Assert.Empty(f.Analyze());
    }

    [Theory]
    [InlineData("linked by a method", true)]
    [InlineData("linked through another method", true)]
    [InlineData("linked by two methods", true)]
    [InlineData("linked twice by one method", true)]
    [InlineData("linked through a local", true)]
    [InlineData("linked in an earlier turn of a loop", true)]
    [InlineData("linked by a method that calls itself", true)]
    [InlineData("linked by a getter in a pattern", true)]
    [InlineData("linked after the change", false)]
    [InlineData("linked to a field that holds something else", false)]
    [InlineData("linked before the source was linked", false)]
    [InlineData("given another object since", false)]
    [InlineData("given another object by a method since", false)]
    [InlineData("linked once the source holds another object", false)]
    public void ConstructorMayNotChangeAFieldItsOwnMethodLinkedToTheParameter(string shape, bool refused)
    {
        var truth = OwnedSlotFragments.Class("Truth", default);
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var third = OwnedSlotFragments.Hold(f.Holder, "Third", f.Box);
        var local = Named("local", f.Box);
        var condition = Named("condition", f.Int32);
        var link = method("Link", Set(Static(other), Static(f.Kept)));
        var forward = method("Forward", Set(Static(third), Static(other)));
        var clear = Do(f.Clearing(Static(other)));
        var clearThird = Do(f.Clearing(Static(third)));
        var size = new Property("Size", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = f.Holder,
            Getter = new PropertyAccessor { Body = Block(Set(Static(other), Static(f.Kept)), Give(f.Number(1))) },
        };
        var again = method("Again", new IfStatement(Use(condition), Block(), Block(Set(Static(other), Static(f.Kept)))));
        again.Body!.Statements = [Let(condition, f.Number(1)), new IfStatement(Use(condition), Block(Do(OnThis(again))), Block(Set(Static(other), Static(f.Kept))))];

        Method method(string name, params Statement[] body)
        {
            return f.Define(f.Holder, name, f.Void, isStatic: false, [], _ => body);
        }

        Statement[] body = shape switch
        {
            "linked by a method" => [Do(OnThis(link)), clear],
            "linked through another method" => [Do(OnThis(method("Outer", Do(OnThis(link))))), clear],
            "linked by two methods" => [Do(OnThis(link)), Do(OnThis(forward)), clearThird],
            "linked twice by one method" => [Do(OnThis(method("Both", Set(Static(other), Static(f.Kept)), Set(Static(third), Static(other))))), clearThird],
            "linked through a local" => [Do(OnThis(method("Swap", Let(local, Static(f.Kept)), Set(Static(f.Kept), Static(other)), Set(Static(other), Use(local))))), clear],
            "linked in an earlier turn of a loop" => [Let(condition, f.Number(1)), new WhileStatement(Use(condition), Block(clear, Do(OnThis(link))))],
            "linked by a method that calls itself" => [Do(OnThis(again)), clear],
            "linked by a getter in a pattern" =>
            [
                Do(new IsPatternExpression(Node(), new ThisExpression(Node(), f.Holder), new PropertyPattern(Node(), f.Holder,
                    [new PropertySubpattern(Node(), size.Name, new ComparisonPattern(Node(), f.Int32, ComparisonKind.Equal, f.Number(1)), f.Int32, new PropertyResult(size, f.Holder, []))]), truth)),
                clear,
            ],
            "linked after the change" => [clear, Do(OnThis(link))],
            "linked to a field that holds something else" => [Do(OnThis(method("Swerve", Set(Static(other), Static(third))))), clear],
            "linked before the source was linked" => [Do(OnThis(method("Both", Set(Static(third), Static(other)), Set(Static(other), Static(f.Kept))))), clearThird],
            "given another object since" => [Do(OnThis(link)), Set(Static(other), New(f.Box)), clear],
            "given another object by a method since" => [Do(OnThis(link)), Do(OnThis(method("Reset", Set(Static(other), New(f.Box))))), clear],
            "linked once the source holds another object" => [Set(Static(f.Kept), New(f.Box)), Do(OnThis(link)), clear],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), .. body], isReadonly: true);

        Assert.Equal(refused ? ["MIST0710"] : [], f.Analyze(truth).Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorKnowsWhichFieldsItsBaseLinked(bool links)
    {
        var get = new FunctionType([], f.Box);
        var fetch = OwnedSlotFragments.Hold(f.Holder, "Fetch", get);
        var start = f.Building(f.Holder, [], _ => [Set(Static(fetch), new LambdaExpression(Node(), [], links ? Static(f.Kept) : New(f.Box), null, isStatic: false, get))]);
        var derived = OwnedSlotFragments.Class("Derived", default);
        derived.BaseType = f.Holder;
        var visit = f.Define(derived, "Visit", f.Void, isStatic: false, [], _ => [Do(f.Clearing(new InvocationExpression(Node(), Static(fetch), [], f.Box, null, [])))]);

        f.Building(derived, [f.Box], p => [Set(Static(f.Kept), p[0]), Do(OnThis(visit))], isReadonly: true).ChainedConstructor = start;

        Assert.Equal(links ? ["MIST0710"] : [], f.Analyze(derived).Select(refusal => refusal.Number.Value));
    }

    [Fact]
    public void ValueALocalFunctionPutsInAnOuterLocalLeavesWithTheResult()
    {
        var kept = Named("kept", f.Box);
        var parameter = new Parameter("x", f.Box);
        var x = new LocalVariable("x", f.Box) { Parameter = parameter };
        var take = new Method("Take", f.Void, [parameter], default) { Body = Block(Set(Use(kept), Use(x))) };
        var leak = f.Define(f.Host, "Leak", f.Box, isStatic: true, [f.Box], p =>
            [Let(kept, New(f.Box)), new LocalFunctionStatement(take, [x]), Do(Calling(take, p[0])), Give(Use(kept))]);

        var refusal = Assert.Single(f.Refusals(f.Box, box => [Do(f.Clearing(Calling(leak, box)))]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void CallThatDoesNotResolveIsNotAFunctionValue()
    {
        Assert.Empty(f.Refusals(f.Box, box => [Do(new InvocationExpression(Node(), new ErrorExpression(Node()), [box], ErrorType.Instance, null, []))]));
    }

    [Fact]
    public void ReassigningALocalEndsWhatItHeld()
    {
        var other = Named("other", f.Box);

        Assert.Empty(f.Refusals(f.Box, box => [Let(other, box), Set(Use(other), New(f.Box)), Do(f.Clearing(Use(other)))]));
    }

    [Fact]
    public void LocalIsReadonlyWhereOnePathGivesItTheValue()
    {
        var other = Named("other", f.Box);
        var condition = Named("condition", f.Int32);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(condition, f.Number(1)),
            Let(other, New(f.Box)),
            new IfStatement(Use(condition), Block(Set(Use(other), box)), null),
            Do(f.Clearing(Use(other))),
        ]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void LocalIsReadonlyWhereAnEarlierTurnOfALoopGivesItTheValue()
    {
        var other = Named("other", f.Box);
        var condition = Named("condition", f.Int32);

        var refusal = Assert.Single(f.Refusals(f.Box, box =>
        [
            Let(condition, f.Number(1)),
            Let(other, New(f.Box)),
            new WhileStatement(Use(condition), Block(Do(f.Clearing(Use(other))), Set(Use(other), box))),
        ]));

        Assert.Equal("MIST0710", refusal.Number.Value);
    }

    [Fact]
    public void DirectChangeKeepsItsOwnRefusal()
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => [Do(f.Clearing(box))]));

        Assert.Equal("MIST0253", refusal.Number.Value);
    }

    private static T Taking<T>(LocalVariable context, T method)
        where T : Method
    {
        method.ContextBindingsList.Add(new ContextBinding(context.Type, context.Name));

        return method;
    }

    private static Expression OnThis(Method method)
    {
        return On(new ThisExpression(Node(), method.DeclaringType!), method);
    }

    private Statement[] Body(string shape, Expression box)
    {
        var other = Named("other", f.Box);
        var holder = Named("holder", f.Holder);
        var slot = Named("slot", f.Slot);
        var tuple = OwnedSlotFragments.Tuple(f.Box, f.Int32);
        var pair = Named("pair", tuple);
        var array = new ConstructedType(new StructType("Array<>", "Standard", new Scope(null), null, null), [f.Box]);
        var boxes = Named("boxes", array);

        return shape switch
        {
            "passed to a method that changes it" => [Do(Calling(f.Wipe, box))],
            "passed on to a method that changes it" => [Do(Calling(f.Twice, box))],
            "passed to a method that stores it" => [Do(Calling(f.Keep, box))],
            "passed to a function value" => [Do(new InvocationExpression(Node(), Use(Named("change", new FunctionType([f.Box], f.Void))), [box], f.Void, null, [f.Box]))],
            "second name" => [Let(other, box), Do(f.Clearing(Use(other)))],
            "second name, field written" => [Let(other, box), Set(Field(Use(other), f.Items), f.Number(0))],
            "second name, pack filled" => [Let(other, box), Set(new SpreadExpression(Node(), Field(Use(other), f.Items), f.Int32), f.Number(0))],
            "returned by a method" => [Do(f.Clearing(Calling(f.Same, box)))],
            "array" => [Let(boxes, new ArrayLiteralExpression(Node(), f.Box, [box], array)), Do(f.Clearing(new IndexExpression(Node(), Use(boxes), f.Number(0), f.Box)))],
            "tuple" => [Let(pair, new TupleLiteralExpression(Node(), [box, f.Number(1)], [null, null], tuple)), Do(f.Clearing(Field(Use(pair), tuple.PositionalFields[0])))],
            "switch arm" => [Let(other, f.Either(box, New(f.Box))), Do(f.Clearing(Use(other)))],
            "pattern" => [new IfStatement(new IsPatternExpression(Node(), box, new TypeTestPattern(Node(), f.Box, other), f.Int32), Block(Do(f.Clearing(Use(other)))), null)],
            "static field" => [Set(Static(f.Saved), box)],
            "field of another object" => [Let(holder, New(f.Holder)), Set(Field(Use(holder), f.Kept), box)],
            "field of another object, through its method" => [Let(holder, New(f.BuildHolder, New(f.Box))), Do(On(Use(holder), f.Replace, box))],
            "object initializer" => [Let(holder, f.NewHolderKeeping(box)), Do(f.Clearing(Field(Use(holder), f.Kept)))],
            "constructor" => [Let(holder, New(f.BuildHolder, box)), Do(f.Clearing(Field(Use(holder), f.Kept)))],
            "struct constructor" => [Let(slot, New(f.BuildSlot, box)), Do(f.Clearing(Field(Use(slot), f.Held)))],
            "struct method" => [Let(slot, New(f.BuildSlot, New(f.Box))), Do(On(Use(slot), f.Put, box)), Do(f.Clearing(Field(Use(slot), f.Held)))],
            "struct field" => [Let(slot, New(f.BuildSlot, New(f.Box))), Set(Field(Use(slot), f.Held), box), Do(f.Clearing(Field(Use(slot), f.Held)))],
            "member that wraps its own object" => [Let(holder, On(box, f.Wrap)), Do(f.Clearing(Field(Use(holder), f.Kept)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }
}