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
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Where a struct receiver a call changes in place must be a location the caller may write and the backend can lend
/// (ownership-v3 Requirement 7.2): an extension member over an owned struct, copyable or not, held at borrowed is refused on
/// readonly storage and through a frozen lease; a change through a pattern variable of an owned struct or through a
/// conditional access reaches a copy; a closure cannot hold a struct's <c>this</c> or a receiver held by location; an async
/// member that fills a slot cannot change its struct receiver, nor any async member the receiver of a copyable struct; and a
/// receiver held by location is outside state to a pure or readonly scope.
/// </summary>
[Trait("Tier", "2")]
public sealed class StructReceiverSiteTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType car;
    private readonly StructType gauge;
    private readonly Field gaugeCount;
    private readonly StructType pos;
    private readonly Field posX;
    private readonly StructType ticket;
    private readonly Field ticketCount;
    private readonly Method punch;

    public StructReceiverSiteTests()
    {
        car = Class("Car", new MemberModifiers { IsOwned = true });
        gauge = Struct("Gauge", DeclarationFragments.Public with { IsOwned = true });
        _ = Hold(gauge, "E", f.Engine);
        gaugeCount = Hold(gauge, "N", f.Int32);
        pos = Struct("Pos", DeclarationFragments.Public with { IsOwned = true });
        posX = Hold(pos, "X", f.Int32);
        ticket = (StructType)LendingConventionTests.Type("linear struct");
        ticketCount = Hold(ticket, "N", f.Int32);
        punch = new Method("Punch", f.Void, [], DeclarationFragments.Public) { DeclaringType = ticket, DeclaredThisTier = ThisTier.Borrowed };
        ticket.MethodsList.Add(punch);
    }

    [Theory]
    [InlineData(false, "readonly local", "MIST0207")]
    [InlineData(false, "frozen lease field", "MIST0231")]
    [InlineData(false, "local", null)]
    [InlineData(true, "readonly local", "MIST0207")]
    [InlineData(true, "frozen lease field", "MIST0231")]
    [InlineData(true, "local", null)]
    public void AnExtensionReceiverHeldAtBorrowedIsAWritableLocationOfTheCaller(bool copyable, string site, string? expected)
    {
        var (type, field) = copyable ? (pos, posX) : (gauge, gaugeCount);
        var block = Block(type);
        var tick = Member(block, "Tick", Run(Assign(Access(Ref(block.Receiver!), field), HandBuiltModel.Literal(f.Int32, 1L))));
        var held = Hold(car, "G", type);
        var c = Bound(new Parameter("c", car, new ParameterModifier(false, false, OwnershipKind.Frozen)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(1) });
        Expression receiver = site == "frozen lease field" ? Access(Ref(c), held, 37) : Ref(new LocalVariable("g", type) { IsReadonly = site == "readonly local", Ownership = OwnershipKind.Owned }, 37);
        var body = HandBuiltModel.Block(Run(CallOn(receiver, tick, 37)));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body).Concat(f.Model.Analyze(new TierAnalyzer(), body)).ToList();

        Assert.True(StructReceivers.ByLocation(tick));
        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("receiver call", "MIST0582")]
    [InlineData("field write", "MIST0582")]
    [InlineData("compound assignment of a field", "MIST0582")]
    [InlineData("increment of a field", "MIST0582")]
    [InlineData("ref lend of a field", "MIST0582")]
    [InlineData("property pattern variable", "MIST0582")]
    [InlineData("moving pattern variable", null)]
    [InlineData("pattern variable over a fresh value", null)]
    public void AChangeThroughALinearStructPatternVariableIsReportedOnce(string shape, string? expected)
    {
        var u = Local("u", ticket, OwnershipKind.Owned);
        var t = shape == "moving pattern variable" ? Local("t", ticket, OwnershipKind.Owned) : Local("t", ticket, infers: true);
        var stamp = Static("Stamp", f.Void, Parameter("n", f.Int32, OwnershipKind.Unrestricted, isRef: true));
        Statement change = shape switch
        {
            "field write" => Run(Assign(Access(Ref(t), ticketCount, 37), HandBuiltModel.Literal(f.Int32, 1L))),
            "compound assignment of a field" => Run(Increment(Access(Ref(t), ticketCount, 37), IncrementForm.None)),
            "increment of a field" => Run(Increment(Access(Ref(t), ticketCount, 37), IncrementForm.Postfix)),
            "ref lend of a field" => Run(Call(stamp, Access(Ref(t), ticketCount, 37))),
            _ => Run(CallOn(Ref(t, 37), punch, 37)),
        };
        Pattern pattern = shape == "property pattern variable"
            ? new PropertyPattern(HandBuiltModel.Node(), ticket, [], t)
            : new TypeTestPattern(HandBuiltModel.Node(), ticket, t);
        Expression scrutinee = shape == "pattern variable over a fresh value" ? New(ticket) : Ref(u);
        var body = HandBuiltModel.Block(
            Declare(u, New(ticket)), new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), scrutinee, pattern, f.Int32), HandBuiltModel.Block(change), null));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body).Concat(f.Model.Analyze(new TierInferenceAnalyzer(), body)).ToList();

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true, "MIST0582")]
    [InlineData(false, null)]
    public void AConditionalReceiverOfAMemberThatChangesItIsACopy(bool conditional, string? expected)
    {
        var t = Local("t", ticket);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(t, 37), punch.Name, punch.ReturnType, isConditional: conditional);
        var body = HandBuiltModel.Block(Run(new InvocationExpression(HandBuiltModel.Node(), access, [], punch.ReturnType, punch, [])));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("punch", "cast of a local", "MIST0582")]
    [InlineData("punch", "switch of locals", "MIST0582")]
    [InlineData("punch", "as over a cast of a local", "MIST0582")]
    [InlineData("punch", "bang over a switch of locals", "MIST0582")]
    [InlineData("punch", "local", null)]
    [InlineData("punch", "identity as of a local", null)]
    [InlineData("punch", "bang of a local", null)]
    [InlineData("punch", "cast of a fresh value", null)]
    [InlineData("drop", "cast of a local", null)]
    [InlineData("take", "cast of a local", "MIST0582")]
    [InlineData("take", "field of a cast of a local", "MIST0582")]
    [InlineData("take", "switch of locals", "MIST0582")]
    [InlineData("take", "as over a cast of a local", "MIST0582")]
    [InlineData("take", "bang over a cast of a local", "MIST0582")]
    [InlineData("take", "bang over a switch of locals", "MIST0582")]
    [InlineData("take", "field of a bang over a cast of a local", "MIST0582")]
    [InlineData("take", "element of a switch of tuple locals", "MIST0582")]
    [InlineData("take", "element of a cast of a tuple local", "MIST0582")]
    [InlineData("take", "element of a tuple local", null)]
    [InlineData("take", "identity as of a local", null)]
    [InlineData("take", "bang of a local", null)]
    [InlineData("take", "local", null)]
    [InlineData("bump", "cast of a local", null)]
    [InlineData("peek", "cast of a local", null)]
    public void AReceiverAMemberChangesInPlaceIsNotACopyOfAPlace(string change, string shape, string? expected)
    {
        var type = change is "punch" or "drop" ? ticket : gauge;
        var member = change switch
        {
            "punch" => punch,
            "drop" => Changing(ticket, "Drop", Assign(Access(This(ticket), ticketCount), HandBuiltModel.Literal(f.Int32, 0L))),
            "take" => Changing(gauge, "Take", Assign(Access(This(gauge), gauge.FieldsList.Single(field => field.Name == "E")), New(f.Engine))),
            "bump" => Changing(gauge, "Bump", Assign(Access(This(gauge), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L))),
            _ => f.Method(gauge, "Peek", ThisTier.Frozen),
        };
        var outer = Struct("Outer", DeclarationFragments.Public with { IsOwned = true });
        var inner = Hold(outer, "G", gauge);
        var pair = Tuple(gauge, f.Int32);
        IMistType held = shape.StartsWith("field of", StringComparison.Ordinal) ? outer : shape.StartsWith("element of", StringComparison.Ordinal) ? pair : type;
        var a = Local("a", held, OwnershipKind.Owned);
        var b = Local("b", held, OwnershipKind.Owned);
        Expression receiver = shape switch
        {
            "cast of a local" => Cast(Ref(a)),
            "switch of locals" => Switch(Ref(a), Ref(b)),
            "identity as of a local" => new AsExpression(HandBuiltModel.Node(), Ref(a), type, AsConversionKind.Identity, null, type),
            "as over a cast of a local" => new AsExpression(HandBuiltModel.Node(), Cast(Ref(a)), type, AsConversionKind.Identity, null, type),
            "bang over a cast of a local" => new ResultIdentityExpression(HandBuiltModel.Node(), Cast(Ref(a))),
            "bang over a switch of locals" => new ResultIdentityExpression(HandBuiltModel.Node(), Switch(Ref(a), Ref(b))),
            "bang of a local" => new ResultIdentityExpression(HandBuiltModel.Node(), Ref(a)),
            "cast of a fresh value" => Cast(New(type)),
            "field of a cast of a local" => Access(Cast(Ref(a)), inner),
            "field of a bang over a cast of a local" => Access(new ResultIdentityExpression(HandBuiltModel.Node(), Cast(Ref(a))), inner),
            "element of a switch of tuple locals" => Access(Switch(Ref(a), Ref(b)), pair.PositionalFields[0]),
            "element of a cast of a tuple local" => Access(Cast(Ref(a)), pair.PositionalFields[0]),
            "element of a tuple local" => Access(Ref(a), pair.PositionalFields[0]),
            _ => Ref(a),
        };
        var body = HandBuiltModel.Block(Declare(a, Made(held, pair)), Declare(b, Made(held, pair)), Run(CallOn(receiver, member, 37)));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), body);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("lambda reaching this", "MIST0582")]
    [InlineData("async local function reaching this", "MIST0581")]
    [InlineData("local function reaching this used as a value", "MIST0582")]
    [InlineData("local function reaching this called directly", null)]
    [InlineData("lambda reaching no this", null)]
    [InlineData("lambda capturing a receiver held by location", "MIST0582")]
    public void AClosureCannotHoldAStructsReceiverLocation(string shape, string? expected)
    {
        var block = Block(pos);
        var located = shape.Contains("receiver held by location", StringComparison.Ordinal);
        Expression reached = located ? Access(Ref(block.Receiver!), posX) : Access(This(pos), posX);
        var write = Run(Assign(reached, HandBuiltModel.Literal(f.Int32, 1L)));
        var lambdaType = f.Model.Interner.GetOrCreateFunctionType([], f.Void);
        Statement closure;
        Statement? use = null;
        if(shape.StartsWith("lambda", StringComparison.Ordinal))
        {
            var lambdaBody = shape == "lambda reaching no this" ? HandBuiltModel.Block() : HandBuiltModel.Block(write);
            closure = Run(new LambdaExpression(HandBuiltModel.Node(37), [], null, lambdaBody, false, lambdaType));
        }
        else
        {
            var step = new Method("Step", f.Void, [], new MemberModifiers { IsAsync = shape.StartsWith("async", StringComparison.Ordinal) })
            {
                Body = HandBuiltModel.Block(write),
                DeclarationNode = HandBuiltModel.Node(37),
            };
            closure = new LocalFunctionStatement(step, []);
            use = shape.EndsWith("value", StringComparison.Ordinal)
                ? Run(new FunctionReferenceExpression(HandBuiltModel.Node(37), null, step, lambdaType))
                : Run(Call(step));
        }

        Statement[] statements = use is null ? [closure, write] : [closure, use];
        var member = located ? Member(block, "Grow", statements)
            : new Method("Grow", f.Void, [], DeclarationFragments.Public) { DeclaringType = pos, Body = HandBuiltModel.Block(statements) };

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), member.Body, member: member);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true, true, false, null)]
    [InlineData(true, true, true, "MIST0581")]
    [InlineData(true, false, true, null)]
    [InlineData(false, true, true, null)]
    public void AnAsyncMemberChangesItsStructReceiverThroughACellUnlessItFillsASlot(bool isAsync, bool changes, bool fillsSlot, string? expected)
    {
        Statement statement = changes ? Run(Assign(Access(This(gauge), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L))) : Declare(Local("n", f.Int32), Access(This(gauge), gaugeCount));
        var tick = new Method("Tick", f.Void, [], DeclarationFragments.Public with { IsAsync = isAsync })
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(statement),
            DeclarationNode = HandBuiltModel.Node(37),
        };
        gauge.MethodsList.Add(tick);
        if(fillsSlot)
        {
            var slot = new AbstractType("ITick", "Probe", new Scope(null), null, null);
            slot.MethodsList.Add(new Method("Tick", f.Void, [], DeclarationFragments.Public with { IsAsync = true }) { DeclaringType = slot });
            gauge.BaseAbstractTypes.Add(slot);
        }

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), tick.Body, types: [gauge], member: tick);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("a field", true, "MIST0581")]
    [InlineData("the whole receiver", true, "MIST0581")]
    [InlineData("the whole receiver", false, null)]
    public void AnAsyncMemberCannotChangeTheReceiverOfACopyableStruct(string written, bool isAsync, string? expected)
    {
        var target = written == "a field" ? Access(This(pos), posX) : (Expression)This(pos);
        Expression value = written == "a field" ? HandBuiltModel.Literal(f.Int32, 1L) : Ref(Local("other", pos));
        var reset = new Method("Reset", f.Void, [], DeclarationFragments.Public with { IsAsync = isAsync })
        {
            DeclaringType = pos,
            Body = HandBuiltModel.Block(Run(Assign(target, value))),
            DeclarationNode = HandBuiltModel.Node(37),
        };
        pos.MethodsList.Add(reset);

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), reset.Body, types: [pos], member: reset);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData(true, "MIST0581")]
    [InlineData(false, null)]
    public void AnAsyncMemberHoldingItsStructReceiverInACellIsNoValue(bool isAsync, string? expected)
    {
        var tick = new Method("Tick", f.Void, [], DeclarationFragments.Public with { IsAsync = isAsync })
        {
            DeclaringType = gauge,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(Run(Assign(Access(This(gauge), gaugeCount), HandBuiltModel.Literal(f.Int32, 1L)))),
        };
        gauge.MethodsList.Add(tick);
        var bound = new FunctionReferenceExpression(HandBuiltModel.Node(37), Ref(Local("g", gauge)), tick, f.Model.Interner.GetOrCreateFunctionType([], f.Void));

        var found = f.Model.Analyze(new SlotBorrowAnalyzer(), HandBuiltModel.Block(Run(bound)), types: [gauge]);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [InlineData("borrowed linear struct parameter", "External")]
    [InlineData("borrowed owned struct parameter", "Own")]
    [InlineData("receiver held by location", "External")]
    [InlineData("copyable receiver held by value", "Own")]
    public void AValueHeldByLocationIsOutsideStateToAPureScope(string shape, string expected)
    {
        LocalVariable read;
        Method member;
        if(shape.EndsWith("parameter", StringComparison.Ordinal))
        {
            read = Bound(Parameter("t", shape.Contains("linear", StringComparison.Ordinal) ? ticket : gauge, OwnershipKind.Borrowed));
            member = new Method("Look", f.Void, [read.Parameter!], DeclarationFragments.Public with { IsStatic = true, IsPure = true })
            {
                DeclaringType = car,
                Body = HandBuiltModel.Block(Declare(Local("n", f.Int32), Ref(read))),
            };
        }
        else
        {
            var block = Block(pos);
            read = block.Receiver!;
            Statement statement = shape == "receiver held by location"
                ? Run(Assign(Access(Ref(read), posX), HandBuiltModel.Literal(f.Int32, 1L)))
                : Declare(Local("n", f.Int32), Access(Ref(read), posX));
            member = Member(block, "Grow", statement);
        }

        var origins = new Origins(member.Body!, member, ScopeKind.Pure);

        Assert.Equal(expected, origins.Of(Ref(read)).ToString());
    }

    [Theory]
    [InlineData("ref to a field of this", "MIST0257")]
    [InlineData("borrowed member of a field", "MIST0257")]
    public void AReadonlyMemberLendingAFieldOfThisByRefIsReportedAsACallOfAChangingMember(string shape, string? expected)
    {
        var meter = Struct("Meter", DeclarationFragments.Public with { IsOwned = true });
        var engine = Hold(meter, "E", f.Engine);
        var held = Hold(meter, "P", f.Vec2);
        var rotate = Static("Rotate", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var widen = f.Method(f.Vec2, "Widen", ThisTier.Borrowed);
        var call = shape == "ref to a field of this" ? Call(rotate, Access(This(meter), engine)) : CallOn(Access(This(meter), held), widen);
        var spin = new Method("Spin", f.Void, [], DeclarationFragments.Public with { IsReadonly = true }) { DeclaringType = meter, Body = HandBuiltModel.Block(Run(call)) };
        meter.MethodsList.Add(spin);

        var found = f.Model.Analyze(new ReadonlyAnalyzer(), spin.Body, types: [meter], member: spin);

        Assert.Equal(expected, found.SingleOrDefault()?.Number.Value);
    }

    [Theory]
    [InlineData("writes a field", 1)]
    [InlineData("writes a field in a local function", 1)]
    [InlineData("lends a field as a slot borrow", 1)]
    public void AGetterChangesItsReceiverThroughItsLocalFunctionsAndSlotBorrows(string shape, int writes)
    {
        var main = Hold(car, "Main", f.Engine);
        var count = Hold(car, "Count", f.Int32);
        var write = Run(Assign(Access(This(car), count), HandBuiltModel.Literal(f.Int32, 7L)));
        var step = new Method("Step", f.Void, [], default) { Body = HandBuiltModel.Block(write) };
        var rotate = Static("Rotate", f.Void, Parameter("e", f.Engine, OwnershipKind.Borrowed, isRef: true));
        var body = shape switch
        {
            "writes a field in a local function" => HandBuiltModel.Block(new LocalFunctionStatement(step, []), Run(Call(step))),
            "lends a field as a slot borrow" => HandBuiltModel.Block(Run(Call(rotate, Access(This(car), main)))),
            _ => HandBuiltModel.Block(write),
        };
        var property = new Property("G", f.Int32, DeclarationFragments.Public) { DeclaringType = car, Getter = new PropertyAccessor { Body = body } };

        Assert.Equal(writes, new ThisTiers().GetterWrites(property, body).Count());
    }

    [Fact]
    public void AValueMadeToBeTheReceiverOfAMemberHeldByLocationIsHeldByItsCaller()
    {
        var block = Block(pos);
        var grow = Member(block, "Grow", Run(Assign(Access(Ref(block.Receiver!), posX), HandBuiltModel.Literal(f.Int32, 1L))));
        var made = New(pos);

        Assert.Contains(made, LentValues.Located([CallOn(made, grow)]));
    }

    private static CastExpression Cast(Expression operand)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, operand.Type, [], operand.Type);
    }

    private Expression Made(IMistType type, TupleType pair)
    {
        return ReferenceEquals(type, pair) ? Literal(pair, New(gauge), HandBuiltModel.Literal(f.Int32, 1L)) : New(type);
    }

    private SwitchExpression Switch(Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 1L), [Arm(first), Arm(second)], first.Type);
    }

    private SwitchArm Arm(Expression result)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, result);
    }

    private Method Changing(StructType owner, string name, Expression change)
    {
        var method = new Method(name, f.Void, [], DeclarationFragments.Public) { DeclaringType = owner, DeclaredThisTier = ThisTier.Borrowed, Body = HandBuiltModel.Block(Run(change)) };
        owner.MethodsList.Add(method);
        return method;
    }

    private CompoundAssignmentExpression Increment(Expression target, IncrementForm form)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), f.Int32, null, form);
    }

    private static StructType Struct(string name, MemberModifiers modifiers)
    {
        return new StructType(name, "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>()) { Modifiers = modifiers };
    }

    private static ExtensionBlock Block(StructType receiver)
    {
        return new ExtensionBlock("self", "Probe", new Scope(null), null)
        {
            ResolvedReceiverType = receiver,
            Receiver = new LocalVariable("self", receiver) { IsReceiver = true },
        };
    }

    private Method Member(ExtensionBlock block, string name, params Statement[] statements)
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