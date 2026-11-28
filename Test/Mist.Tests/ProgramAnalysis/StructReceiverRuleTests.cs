using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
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
    private readonly StructType gauge;
    private readonly Field gaugeCount;
    private readonly ExtensionBlock block;

    public StructReceiverRuleTests()
    {
        widen = f.Method(f.Vec2, "Widen", ThisTier.Borrowed);
        var point = new StructType("Point", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
        qx = Hold(point, "X", f.Int32);
        car = Class("Car", new MemberModifiers { IsOwned = true });
        v = Hold(car, "V", f.Vec2);
        q = Hold(car, "Q", point);
        count = Hold(car, "Count", f.Int32);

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
    [InlineData(OwnershipKind.Frozen, "MIST0231")]
    [InlineData(OwnershipKind.Borrowed, null)]
    public void ACopyableStructFieldChangedInPlaceIsProvidedItsHoldersTier(OwnershipKind holder, string? expected)
    {
        var c = Bound(new Parameter("c", car, new ParameterModifier(false, false, holder)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(1) });
        var body = HandBuiltModel.Block(Run(CallOn(Access(Ref(c), v), widen, 37)));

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
    [InlineData("a copyable struct field read", ThisTier.ReadonlyRef)]
    public void AMemberChangingAStructFieldInPlaceNeedsBorrowed(string shape, ThisTier expected)
    {
        var get = f.Method(f.Vec2, "Get", ThisTier.ReadonlyRef);
        var self = This(car);
        Statement statement = shape switch
        {
            "a copyable struct field changed in place" => Run(CallOn(Access(self, v), widen)),
            "a field of an ordinary struct field written" => Run(Assign(Access(Access(self, q), qx), HandBuiltModel.Literal(f.Int32, 1L))),
            _ => Run(CallOn(Access(self, v), get)),
        };
        var member = f.Body(car, "Grow", null, statement);

        Assert.Equal(expected, ThisTiers.Source(member, member.Body, new ThisTiers()));
    }

    [Theory]
    [InlineData("writes a field", "MIST0571")]
    [InlineData("writes through a struct field", "MIST0571")]
    [InlineData("reads", null)]
    public void AGetterThatChangesItsReceiverIsRefusedOnceAtTheWrite(string shape, string? expected)
    {
        Expression target = shape == "writes through a struct field" ? Access(Access(This(car), v, 1), f.Vec2.FieldsList[0], 37) : Access(This(car), count, 37);
        Statement first = shape == "reads" ? Declare(Local("n", f.Int32), Access(This(car), count)) : Run(Assign(target, HandBuiltModel.Literal(f.Int32, 7L)));
        var body = HandBuiltModel.Block(first, new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1L), f.Int32));
        var property = new Property("G", f.Int32, DeclarationFragments.Public) { DeclaringType = car, Getter = new PropertyAccessor { Body = body } };
        car.PropertiesList.Add(property);

        var found = f.Model.Analyze(new TierAnalyzer(), body, member: property);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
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
    [InlineData(true, "MIST0207")]
    [InlineData(false, null)]
    public void AReadonlyLocalChangedInPlaceIsReportedOnceAsReadonlyStorage(bool isReadonly, string? expected)
    {
        var p = new LocalVariable("p", f.Vec2) { IsReadonly = isReadonly };
        var body = HandBuiltModel.Block(Run(CallOn(Ref(p, 37), widen)));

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
    [InlineData("method", "MIST0580")]
    [InlineData("constructor", null)]
    public void AssigningThisOfAnOwnedStructIsReportedOnceOutsideConstruction(string shape, string? expected)
    {
        var member = shape == "constructor" ? new Constructor("Gauge", gauge, [], DeclarationFragments.Public) { DeclaringType = gauge }
            : new Method("Reset", f.Void, [], DeclarationFragments.Public) { DeclaringType = gauge };
        var body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(37), gauge), New(gauge), gauge)));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body, member: member);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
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