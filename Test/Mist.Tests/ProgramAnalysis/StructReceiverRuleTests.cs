using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A struct receiver a member changes in place is its storage (ownership-v3 Requirement 7.2): its provided tier is that of its
/// nearest class holder or tiered root across struct fields, copyable fields included, and so is the demand a body makes
/// through such a path; a getter, which holds its receiver at readonly ref, is refused once at each write it makes to it; an
/// extension member over an owned struct held at borrowed takes the caller's location, whose fields it may write and lend;
/// readonly storage cannot be such a receiver; and <c>this</c> is never assigned as a whole outside construction.
/// </summary>
[Trait("Tier", "2")]
public sealed class StructReceiverRuleTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car;
    private readonly Field v;
    private readonly Field q;
    private readonly Field qx;
    private readonly Field count;
    private readonly Method widen;
    private readonly Method bump;
    private readonly Method look;
    private readonly Property level;
    private readonly Indexer slot;
    private readonly Property grows;
    private readonly Field tq;
    private readonly Field clr;
    private readonly Method offset;
    private readonly Method isEmpty;
    private readonly StructType gauge;
    private readonly Field gaugeCount;
    private readonly ExtensionBlock block;

    public StructReceiverRuleTests()
    {
        widen = f.Method(f.Vec2, "Widen", ThisTier.Borrowed);
        var point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        qx = Hold(point, "X", f.Int32);
        bump = new Method("Bump", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = point,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(point), qx), HandBuiltModel.Literal(f.Int32, 1L)))),
        };
        point.MethodsList.Add(bump);
        look = new Method("Look", f.Int32, [], DeclarationFragments.Public)
        {
            DeclaringType = point,
            Body = HandBuiltModel.Block(new ReturnStatement(Access(This(point), qx), f.Int32)),
        };
        point.MethodsList.Add(look);
        PropertyAccessor writes()
        {
            return new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(point), qx), HandBuiltModel.Literal(f.Int32, 1L)))) };
        }

        PropertyAccessor reads()
        {
            return new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(Access(This(point), qx), f.Int32)) };
        }

        level = new Property("Level", f.Int32, DeclarationFragments.Public) { DeclaringType = point, Getter = reads(), Setter = writes() };
        point.PropertiesList.Add(level);
        slot = new Indexer(f.Int32, [new Parameter("i", f.Int32)], DeclarationFragments.Public) { DeclaringType = point, Getter = reads(), Setter = writes() };
        point.IndexersList.Add(slot);
        grows = new Property("Grows", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = point,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(point), qx), HandBuiltModel.Literal(f.Int32, 1L))), new ReturnStatement(Access(This(point), qx), f.Int32)) },
        };
        point.PropertiesList.Add(grows);
        var drawing = new StructType("ClrPoint", "System.Drawing", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsClrProjected = true } };
        offset = new Method("Offset", f.Void, [], DeclarationFragments.Public with { IsClrProjected = true }) { DeclaringType = drawing };
        isEmpty = new Method("IsEmpty", f.Int32, [], DeclarationFragments.Public with { IsClrProjected = true, IsReadonly = true }) { DeclaringType = drawing };
        drawing.MethodsList.AddRange([offset, isEmpty]);
        car = Class("Car", new MemberModifiers { IsOwned = true });
        v = Hold(car, "V", f.Vec2);
        q = Hold(car, "Q", point);
        count = Hold(car, "Count", f.Int32);
        tq = Hold(car, "T", Tuple(point, f.Int32));
        clr = Hold(car, "P", drawing);

        gauge = new StructType("Gauge", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true },
        };
        _ = Hold(gauge, "E", f.Engine);
        gaugeCount = Hold(gauge, "N", f.Int32);
        block = new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = gauge,
            Receiver = new LocalVariable("self", gauge) { IsReceiver = true },
        };
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, false, "MIST0231")]
    [InlineData(OwnershipKind.Borrowed, false, null)]
    [InlineData(OwnershipKind.Frozen, true, "MIST0231")]
    [InlineData(OwnershipKind.Borrowed, true, null)]
    public void ACopyableStructFieldChangedInPlaceIsProvidedItsHoldersTier(OwnershipKind holder, bool ordinary, string? expected)
    {
        var c = Bound(new Parameter("c", car, new ParameterModifier(false, false, holder)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(1) });
        var body = HandBuiltModel.Block(Run(ordinary ? CallOn(Access(Ref(c), q), bump, 37) : CallOn(Access(Ref(c), v), widen, 37)));

        var found = f.Model.Analyze(new TierAnalyzer(), body);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void AnUntieredCopyableStructLocalIsTheCallersOwnCopy()
    {
        var p = Local("p", f.Vec2);
        var body = HandBuiltModel.Block(Declare(p, New(f.Vec2)), Run(CallOn(Ref(p), widen)));

        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body));
    }

    [Theory]
    [InlineData("a copyable struct field changed in place", ThisTier.Borrowed)]
    [InlineData("a field of an ordinary struct field written", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field changed in place", ThisTier.Borrowed)]
    [InlineData("a copyable struct field read", ThisTier.ReadonlyRef)]
    [InlineData("an ordinary struct field's setter used", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field's indexer setter used", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field changed through a copy of this", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field set through a copy of this", ThisTier.Borrowed)]
    [InlineData("a field of an ordinary struct field written through a copy of this", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field changed through a pattern variable of this", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field changed through a with view of this", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field's reading member called", ThisTier.ReadonlyRef)]
    [InlineData("an ordinary struct field's getter read", ThisTier.ReadonlyRef)]
    [InlineData("an ordinary struct field's reading member called through a copy of this", ThisTier.ReadonlyRef)]
    [InlineData("an ordinary struct field's changing getter read", ThisTier.Borrowed)]
    [InlineData("an ordinary struct field's changing getter read through a copy of this", ThisTier.Borrowed)]
    [InlineData("an ordinary struct tuple element changed in place", ThisTier.Borrowed)]
    [InlineData("a .NET struct field changed in place", ThisTier.Borrowed)]
    [InlineData("a .NET struct field's readonly member called", ThisTier.ReadonlyRef)]
    public void AMemberChangingAStructFieldInPlaceNeedsBorrowed(string shape, ThisTier expected)
    {
        var get = f.Method(f.Vec2, "Get", ThisTier.ReadonlyRef);
        var self = This(car);
        var me = Local("me", car, infers: true);
        var k = Local("k", car);
        Statement statement = shape switch
        {
            "a copyable struct field changed in place" => Run(CallOn(Access(self, v), widen)),
            "a field of an ordinary struct field written" => Run(Assign(Access(Access(self, q), qx), HandBuiltModel.Literal(f.Int32, 1L))),
            "an ordinary struct field changed in place" => Run(CallOn(Access(self, q), bump)),
            "an ordinary struct field's setter used" => Run(Assign(Level(Access(self, q)), HandBuiltModel.Literal(f.Int32, 2L))),
            "an ordinary struct field's indexer setter used" => Run(Assign(Slot(Access(self, q)), HandBuiltModel.Literal(f.Int32, 2L))),
            "an ordinary struct field changed through a copy of this" => HandBuiltModel.Block(Declare(me, self), Run(CallOn(Access(Ref(me), q), bump))),
            "an ordinary struct field set through a copy of this" => HandBuiltModel.Block(Declare(me, self), Run(Assign(Level(Access(Ref(me), q)), HandBuiltModel.Literal(f.Int32, 2L)))),
            "a field of an ordinary struct field written through a copy of this" => HandBuiltModel.Block(Declare(me, self), Run(Assign(Access(Access(Ref(me), q), qx), HandBuiltModel.Literal(f.Int32, 1L)))),
            "an ordinary struct field changed through a pattern variable of this" => new IfStatement(
                new IsPatternExpression(HandBuiltModel.Node(), self, new TypeTestPattern(HandBuiltModel.Node(), car, k), f.Int32),
                HandBuiltModel.Block(Run(CallOn(Access(Ref(k), q), bump))), null),
            "an ordinary struct field changed through a with view of this" => new WithBlockStatement(self, HandBuiltModel.Block(Run(CallOn(Access(Ref(k), q), bump))), k),
            "an ordinary struct field's reading member called" => Run(CallOn(Access(self, q), look)),
            "an ordinary struct field's getter read" => Declare(Local("n", f.Int32), Level(Access(self, q))),
            "an ordinary struct field's reading member called through a copy of this" => HandBuiltModel.Block(Declare(me, self), Run(CallOn(Access(Ref(me), q), look))),
            "an ordinary struct field's changing getter read" => Declare(Local("n", f.Int32), Grows(Access(self, q))),
            "an ordinary struct field's changing getter read through a copy of this" => HandBuiltModel.Block(Declare(me, self), Declare(Local("n", f.Int32), Grows(Access(Ref(me), q)))),
            "an ordinary struct tuple element changed in place" => Run(CallOn(Access(Access(self, tq), ((TupleType)tq.Type).PositionalFields[0]), bump)),
            "a .NET struct field changed in place" => Run(CallOn(Access(self, clr), offset)),
            "a .NET struct field's readonly member called" => Run(CallOn(Access(self, clr), isEmpty)),
            _ => Run(CallOn(Access(self, v), get)),
        };
        var member = f.Body(car, "Grow", null, statement);

        Assert.Equal(expected, ThisTiers.Source(member, member.Body, new ThisTiers()));
    }

    [Theory]
    [InlineData("call", ThisTier.Frozen, "MIST0231 MIST0232")]
    [InlineData("setter", ThisTier.ReadonlyRef, "MIST0231 MIST0232")]
    [InlineData("indexer setter", ThisTier.Frozen, "MIST0231 MIST0232")]
    [InlineData("call through a with view", ThisTier.Frozen, "MIST0232")]
    [InlineData("owned field call", ThisTier.Frozen, "MIST0232")]
    [InlineData("call through a copy of this", ThisTier.Frozen, "MIST0232")]
    [InlineData("call through a pattern variable", ThisTier.Frozen, "MIST0231 MIST0232")]
    [InlineData("changing getter", ThisTier.Frozen, "MIST0231 MIST0232")]
    [InlineData("tuple element call", ThisTier.Frozen, "MIST0231 MIST0232")]
    [InlineData("call", ThisTier.Borrowed, "")]
    [InlineData("reading call", ThisTier.Frozen, "")]
    public void AMemberDeclaredBelowWhatItsStructFieldChangesNeedIsReportedByItsClauseAndAtTheChange(string shape, ThisTier declared, string expected)
    {
        var self = This(car);
        var k = Local("k", car);
        var me = Local("me", car, infers: true);
        var engine = Hold(car, "Main", f.Engine);
        var rev = f.Method(f.Engine, "Rev", ThisTier.Borrowed);
        Statement statement = shape switch
        {
            "setter" => Run(Assign(Level(Access(self, q)), HandBuiltModel.Literal(f.Int32, 2L))),
            "indexer setter" => Run(Assign(Slot(Access(self, q)), HandBuiltModel.Literal(f.Int32, 2L))),
            "call through a with view" => new WithBlockStatement(self, HandBuiltModel.Block(Run(CallOn(Access(Ref(k), q), bump))), k),
            "owned field call" => Run(CallOn(Access(self, engine), rev)),
            "reading call" => Run(CallOn(Access(self, q), look)),
            "call through a copy of this" => HandBuiltModel.Block(Declare(me, self), Run(CallOn(Access(Ref(me), q), bump))),
            "call through a pattern variable" => new IfStatement(
                new IsPatternExpression(HandBuiltModel.Node(), self, new TypeTestPattern(HandBuiltModel.Node(), car, k), f.Int32),
                HandBuiltModel.Block(Run(CallOn(Access(Ref(k), q), bump))), null),
            "changing getter" => Declare(Local("n", f.Int32), Grows(Access(self, q))),
            "tuple element call" => Run(CallOn(Access(Access(self, tq), ((TupleType)tq.Type).PositionalFields[0]), bump)),
            _ => Run(CallOn(Access(self, q), bump)),
        };
        var member = new Method("Peek", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = car,
            DeclaredThisTier = declared,
            Body = HandBuiltModel.Block(statement),
            DeclarationNode = HandBuiltModel.Node(),
        };
        car.MethodsList.Add(member);

        var found = f.Model.Analyze(new TierAnalyzer(), member.Body!, member: member);

        Assert.Equal(expected.Split(' ', StringSplitOptions.RemoveEmptyEntries), found.Select(diagnostic => diagnostic.Number.Value).Order());
    }

    [Theory]
    [InlineData("swap", ThisTier.Frozen, "MIST0232")]
    [InlineData("replace", ThisTier.Frozen, "MIST0232")]
    [InlineData("assign", ThisTier.Frozen, "MIST0232")]
    [InlineData("writable ref", ThisTier.Frozen, "MIST0232")]
    [InlineData("swap", ThisTier.ReadonlyRef, "MIST0232")]
    [InlineData("swap", ThisTier.Borrowed, null)]
    [InlineData("assign", ThisTier.Borrowed, null)]
    public void AMemberWritingACopyableStructsWholeThisNeedsBorrowed(string write, ThisTier declared, string? expected)
    {
        var member = WholeThisWriter(write, declared);

        var found = f.Model.Analyze(new TierAnalyzer(), member.Body!, member: member);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("assign")]
    [InlineData("writable ref")]
    public void AnUndeclaredMemberWritingACopyableStructsWholeThisInfersBorrowed(string write)
    {
        var member = WholeThisWriter(write, declared: null);

        Assert.Equal(ThisTier.Borrowed, ThisTiers.Source(member, member.Body, new ThisTiers()));
    }

    private Method WholeThisWriter(string write, ThisTier? declared)
    {
        var other = new Parameter("o", f.Vec2, new ParameterModifier(false, true, OwnershipKind.Borrowed)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(1) };
        var o = Bound(other);
        var self = This(f.Vec2);
        Statement statement = write switch
        {
            "swap" => Run(new SwapExpression(HandBuiltModel.Node(), self, Ref(o), f.Void)),
            "replace" => Declare(Local("old", f.Vec2), new ReplaceExpression(HandBuiltModel.Node(), self, Ref(o), f.Vec2)),
            "writable ref" => Declare(new LocalVariable("me", f.Vec2) { IsRef = true }, self),
            _ => Run(Assign(self, Ref(o))),
        };
        var member = new Method("Flip", f.Void, [other], DeclarationFragments.Public)
        {
            DeclaringType = f.Vec2,
            DeclaredThisTier = declared,
            Body = HandBuiltModel.Block(statement),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Vec2.MethodsList.Add(member);
        return member;
    }

    [Theory]
    [InlineData("writes a field", "MIST0571")]
    [InlineData("writes through a struct field", "MIST0571")]
    [InlineData("writes through an owned field", "MIST0571")]
    [InlineData("exchanges a field", "MIST0571")]
    [InlineData("binds a writable ref to a field", "MIST0571")]
    [InlineData("lends a field by ref", "MIST0571")]
    [InlineData("writes through a pattern variable", "MIST0571")]
    [InlineData("indexer writes a field", "MIST0571")]
    [InlineData("extension getter writes a field", "MIST0571")]
    [InlineData("getter of an ordinary type writes a field", null)]
    [InlineData("changes an ordinary struct field in place", "MIST0231 MIST0571")]
    [InlineData("reads", null)]
    public void AGetterThatChangesItsReceiverIsRefusedAtTheWrite(string shape, string? expected)
    {
        var declaring = shape.StartsWith("getter of an ordinary type", StringComparison.Ordinal) ? Class("Plain", default) : car;
        var written = shape.StartsWith("getter of an ordinary type", StringComparison.Ordinal) ? Hold(declaring, "Count", f.Int32) : count;
        var extension = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = car, Receiver = new LocalVariable("self", car) { IsReceiver = true } };
        var k = Local("k", car);
        var engine = Hold(car, "Main", f.Engine);
        Expression self = shape.StartsWith("extension", StringComparison.Ordinal) ? Ref(extension.Receiver!) : This(declaring);
        Statement first = shape switch
        {
            "reads" => Declare(Local("n", f.Int32), Access(This(car), count)),
            "changes an ordinary struct field in place" => Run(CallOn(Access(This(car), q, 37), bump, 37)),
            "writes through a struct field" => Run(Assign(Access(Access(This(car), v, 1), f.Vec2.FieldsList[0], 37), HandBuiltModel.Literal(f.Int32, 7L))),
            "writes through an owned field" => Run(Assign(Access(Access(This(car), engine, 1), f.Rpm, 37), HandBuiltModel.Literal(f.Int32, 7L))),
            "exchanges a field" => Run(new SwapExpression(HandBuiltModel.Node(), Access(This(car), count, 37), Ref(Local("m", f.Int32)), f.Int32)),
            "binds a writable ref to a field" => Declare(new LocalVariable("r", f.Int32) { IsRef = true }, Access(This(car), count, 37)),
            "lends a field by ref" => Run(Call(Static("Stamp", f.Void, Parameter("n", f.Int32, OwnershipKind.Unrestricted, isRef: true)), Access(This(car), count, 37))),
            "writes through a pattern variable" => new IfStatement(
                new IsPatternExpression(HandBuiltModel.Node(), This(car), new TypeTestPattern(HandBuiltModel.Node(), car, k), f.Int32),
                HandBuiltModel.Block(Run(Assign(Access(Ref(k), count, 37), HandBuiltModel.Literal(f.Int32, 7L)))), null),
            _ => Run(Assign(Access(self, written, 37), HandBuiltModel.Literal(f.Int32, 7L))),
        };
        var body = HandBuiltModel.Block(first, new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32));
        object member;
        if(shape.StartsWith("indexer", StringComparison.Ordinal))
        {
            var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], DeclarationFragments.Public) { DeclaringType = car, Getter = new PropertyAccessor { Body = body } };
            car.IndexersList.Add(indexer);
            member = indexer;
        }
        else
        {
            var property = new Property("G", f.Int32, DeclarationFragments.Public)
            {
                DeclaringType = shape.StartsWith("extension", StringComparison.Ordinal) ? null : declaring,
                DeclaringBlock = shape.StartsWith("extension", StringComparison.Ordinal) ? extension : null,
                Getter = new PropertyAccessor { Body = body },
            };
            if(property.DeclaringType is { } holder)
            {
                holder.PropertiesList.Add(property);
            }

            member = property;
        }

        var found = f.Model.Analyze(new TierAnalyzer(), body, member: member);

        Assert.Equal(expected?.Split(' ') ?? [], found.Select(diagnostic => diagnostic.Number.Value).Order());
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void ASetterMayChangeItsReceiver()
    {
        var body = HandBuiltModel.Block(Run(Assign(Access(This(car), count), HandBuiltModel.Literal(f.Int32, 7L))));
        var property = new Property("S", f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = car,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32)) },
            Setter = new PropertyAccessor { Body = body },
        };
        car.PropertiesList.Add(property);

        Assert.Empty(f.Model.Analyze(new TierAnalyzer(), body, member: property));
    }

    [Fact]
    public void AnOwnedStructReceiverHeldAtBorrowedIsTheCallersLocationWhoseFieldsMayBeLent()
    {
        var tick = Member("Tick", Run(Assign(Access(Ref(block.Receiver!), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L))));
        var look = Member("Look", Run(CallOn(Access(Ref(block.Receiver!), gaugeCount), f.Method(f.Int32, "Read", ThisTier.ReadonlyRef))));

        Assert.True(StructReceivers.ByLocation(tick));
        Assert.False(StructReceivers.ByLocation(look));
        Assert.Null(ReadonlyStorage.Of(Access(Ref(block.Receiver!), gaugeCount), tick));
        Assert.Equal("MIST0207", ReadonlyStorage.Of(Ref(block.Receiver!), tick)?.Descriptor.Number.Value);
        Assert.Equal("MIST0207", ReadonlyStorage.Of(Access(Ref(block.Receiver!), gaugeCount), look)?.Descriptor.Number.Value);
    }

    [Theory]
    [InlineData("readonly local", "MIST0207")]
    [InlineData("foreach variable", "MIST0207")]
    [InlineData("local", null)]
    public void AReadonlyLocalChangedInPlaceIsReportedOnceAsReadonlyStorage(string shape, string? expected)
    {
        var p = new LocalVariable("p", f.Vec2) { IsReadonly = shape != "local" };
        Statement change = Run(CallOn(Ref(p, 37), widen));
        var body = shape == "foreach variable"
            ? HandBuiltModel.Block(new ForEachStatement(p, Ref(Local("ps", f.Vec2)), HandBuiltModel.Block(change)))
            : HandBuiltModel.Block(change);

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Fact]
    public void AReceiverOfALocatedExtensionMemberThatIsNoLocationIsReportedOnce()
    {
        var tick = Member("Tick", Run(Assign(Access(Ref(block.Receiver!), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L))));
        var holder = Class("Holder", new MemberModifiers { IsOwned = true });
        var property = new Property("G", gauge, DeclarationFragments.Public) { DeclaringType = holder, Getter = new PropertyAccessor() };
        var h = Local("h", holder);
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(h), "G", gauge, member: new PropertyResult(property, holder, []));
        var body = HandBuiltModel.Block(Run(CallOn(read, tick)));

        var found = Assert.Single(f.Model.Analyze(new SlotBorrowAnalyzer(), body));
        Assert.Equal("MIST0582", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Theory]
    [InlineData("method", "assign", "MIST0580")]
    [InlineData("method", "compound", "MIST0580")]
    [InlineData("method", "writable ref", "MIST0580")]
    [InlineData("method", "readonly ref", null)]
    [InlineData("constructor", "assign", null)]
    [InlineData("constructor", "writable ref", null)]
    public void AssigningThisOfAnOwnedStructIsReportedOnceOutsideConstruction(string shape, string write, string? expected)
    {
        var member = shape == "constructor" ? new Constructor("Gauge", gauge, [], DeclarationFragments.Public) { DeclaringType = gauge }
            : new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = gauge };
        var self = new ThisExpression(HandBuiltModel.Node(37), gauge);
        Statement statement = write switch
        {
            "compound" => Run(new CompoundAssignmentExpression(HandBuiltModel.Node(), self, BinaryOperatorKind.Add, New(gauge), gauge, null, IncrementForm.None)),
            "writable ref" => Declare(new LocalVariable("me", gauge) { IsRef = true }, self),
            "readonly ref" => Declare(new LocalVariable("me", gauge) { IsRef = true, IsReadonly = true }, self),
            _ => Run(new AssignmentExpression(HandBuiltModel.Node(), self, New(gauge), gauge)),
        };
        var body = HandBuiltModel.Block(statement);

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body, member: member);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
        Assert.All(found, diagnostic => Assert.EndsWith(
            "Change its fields instead, or write a static member that takes the struct as a 'borrowed ref' parameter and leaves another value there.", diagnostic.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStructMemberChangingAFieldThroughALocatedExtensionMemberIsNotReadonly(bool changes, bool readonlyInferred)
    {
        var tick = Member("Tick", Run(Assign(Access(Ref(block.Receiver!), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L))));
        var look = Member("Look", Declare(Local("n", f.Int32), Access(Ref(block.Receiver!), gaugeCount)));
        var outer = new StructType("Outer", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsOwned = true } };
        var held = Hold(outer, "G", gauge);
        var run = new Method("Run", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = outer,
            Body = HandBuiltModel.Block(Run(CallOn(Access(This(outer), held), changes ? tick : look))),
        };
        outer.MethodsList.Add(run);

        Assert.Equal(readonlyInferred, new ReadonlyInference().IsReadonly(run));
    }

    private MemberAccessExpression Level(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, level.Name, level.Type, member: new PropertyResult(level, receiver.Type, []));
    }

    private MemberAccessExpression Grows(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, grows.Name, grows.Type, member: new PropertyResult(grows, receiver.Type, []));
    }

    private IndexExpression Slot(Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = slot };
    }

    private Method Member(string name, params Statement[] statements)
    {
        var method = new Method(name, f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(statements),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(method);
        return method;
    }
}