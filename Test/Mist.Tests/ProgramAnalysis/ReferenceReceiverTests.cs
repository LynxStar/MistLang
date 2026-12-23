using Mist.ProgramAnalysis;
using Mist.ProgramModel;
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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class ReferenceReceiverTests
{
    private const string Computed = "a computed value";
    private const string Awaited = "a selection in a call that awaits";
    private const string Returned = "a returned reference in a call that awaits";
    private const string Spanned = "a span element in a call that awaits";

    private readonly FrameFragments f = new();
    private readonly StructType owned = HandBuiltModel.OwnedStruct("Core");
    private readonly StructType engine = HandBuiltModel.OwnedStruct("Engine");
    private readonly StructType outer = HandBuiltModel.Struct("Outer");
    private readonly StructType byteType = new("Byte", "Standard", new Scope(null), null, null);
    private readonly StructType intType = new("Int32", "Standard", new Scope(null), null, null);
    private readonly StructType uintType = new("UInt32", "Standard", new Scope(null), null, null);
    private readonly ConstructedType task;

    public ReferenceReceiverTests()
    {
        task = new ConstructedType(new ClassType("Task<>", "Standard", new Scope(null), null, null), [f.Point]);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("ref-local")]
    [InlineData("parameter")]
    [InlineData("this")]
    [InlineData("field")]
    [InlineData("field-of-an-object")]
    [InlineData("field-of-a-struct-field")]
    [InlineData("array-element")]
    [InlineData("ref-call")]
    [InlineData("ref-property")]
    [InlineData("switch")]
    [InlineData("switch-of-one-place")]
    [InlineData("switch-of-this")]
    [InlineData("switch-of-array-elements")]
    [InlineData("switch-of-ref-calls")]
    [InlineData("switch-of-readonly-fields")]
    [InlineData("switch-of-an-assignment")]
    [InlineData("nested-switch")]
    [InlineData("cast-switch")]
    [InlineData("coalesce")]
    [InlineData("coalesce-of-one-place")]
    [InlineData("coalesce-of-a-switch")]
    [InlineData("switch-of-a-coalesce")]
    [InlineData("coalesce-of-a-conditional-field")]
    [InlineData("coalesce-of-a-byte-place")]
    [InlineData("coalesce-of-an-int-literal")]
    [InlineData("switch-of-a-widened-assignment")]
    [InlineData("switch-of-a-narrowed-property-assignment")]
    [InlineData("switch-of-an-unresolved-name")]
    [InlineData("owned-field-of-a-switch")]
    public void AReceiverThatLendsALocationIsAccepted(string shape)
    {
        Assert.Null(Refused(Receiver(shape)));
    }

    [Theory]
    [InlineData("call", "the result of 'Make'")]
    [InlineData("property", "property 'Current'")]
    [InlineData("literal", "a literal")]
    [InlineData("field-of-a-call", "a field of the result of 'MakeOuter'")]
    [InlineData("assignment", Computed)]
    [InlineData("cast", Computed)]
    [InlineData("switch-of-values", Computed)]
    [InlineData("switch-of-properties", Computed)]
    [InlineData("nested-switch-of-values", Computed)]
    [InlineData("coalesce-of-values", Computed)]
    [InlineData("switch-of-enums", Computed)]
    [InlineData("switch-of-widened-places", Computed)]
    [InlineData("coalesce-of-a-widened-switch", Computed)]
    [InlineData("coalesce-of-a-narrowed-literal", Computed)]
    [InlineData("switch-of-a-narrowed-coalesce", Computed)]
    [InlineData("coalesce-of-a-narrowed-switch", Computed)]
    [InlineData("coalesce-of-a-literal-of-other-sign", Computed)]
    [InlineData("switch-of-a-narrowed-assignment", Computed)]
    [InlineData("field-of-a-switch", "a field of a computed value")]
    [InlineData("owned-field-of-a-switch-of-values", "a field of a computed value")]
    public void AReceiverThatIsOnlyAValueIsRefused(string shape, string expected)
    {
        Assert.Equal(expected, Refused(Receiver(shape)));
    }

    [Fact]
    public void AConditionalReceiverIsRefused()
    {
        var slot = f.ClrExtension(ByRefDirection.Ref);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Local("c"), slot.Name, slot.ReturnType, isConditional: true);

        Assert.Equal("the value read by '?.'", Refused(new InvocationExpression(HandBuiltModel.Node(), callee, [], slot.ReturnType, slot, [])));
    }

    [Theory]
    [InlineData("Byte", "a 'byte' converted to 'int'")]
    [InlineData("Int32", null)]
    public void AReceiverThatMustWidenIsAConvertedValue(string given, string? expected)
    {
        var receiver = Local("n", given == "Byte" ? byteType : intType);

        Assert.Equal(expected, Refused(FrameFragments.Call(taking(ByRefDirection.Ref), receiver, 0)));
        Assert.Equal(expected, ReferenceReceivers.Temporary(FrameFragments.Call(taking(ByRefDirection.In), receiver, 0)));

        Method taking(ByRefDirection direction)
        {
            return new Method("Push", f.Integer, [], new MemberModifiers { IsClrProjected = true })
            {
                ClrReceiver = f.ClrExtension(direction).ClrReceiver,
                ProjectedBlock = new ExtensionBlock("x", "Probe", new Scope(null), null) { ResolvedReceiverType = intType },
            };
        }
    }

    [Theory]
    [InlineData("argument", "method", Awaited)]
    [InlineData("argument", "lambda", null)]
    [InlineData("argument", "async-lambda", Awaited)]
    [InlineData("deferred-argument", "method", null)]
    [InlineData("arm", "method", Awaited)]
    [InlineData("arm", "lambda", Awaited)]
    [InlineData("promoted-argument", "method", Awaited)]
    [InlineData("plain-argument", "method", null)]
    public void ASelectionCannotBeHeldAcrossAnAwait(string where, string body, string? expected)
    {
        var awaited = AwaitedRead();
        var read = new Method("Read", f.Point, [], new MemberModifiers { IsStatic = true });
        var relay = new Method("Relay", f.Point, [], new MemberModifiers { IsStatic = true });
        var drops = new TaskDropRegistry();
        drops.RecordCall(relay, read);
        if(where == "promoted-argument")
        {
            drops.RecordDrop(read);
        }

        Expression argument = where switch
        {
            "argument" => awaited,
            "deferred-argument" => new LambdaExpression(HandBuiltModel.Node(), [], awaited, null, false, Function(f.Point)),
            _ => FrameFragments.Call(relay, null, 0),
        };
        var call = FrameFragments.Call(
            f.ClrExtension(ByRefDirection.Ref), Switch(f.Point, Local("a"), where == "arm" ? awaited : Local("b")), 0, where == "arm" ? [] : [argument]);

        Assert.Equal(expected, ReferenceReceivers.Refused(call, Root(call, body), null, drops));
    }

    [Theory]
    [InlineData("getter", true)]
    [InlineData("member-getter", true)]
    [InlineData("indexer", true)]
    [InlineData("getter-through-a-getter", true)]
    [InlineData("getter-through-a-method", true)]
    [InlineData("setter", true)]
    [InlineData("constructor", true)]
    [InlineData("operator", true)]
    [InlineData("abstract-getter", false)]
    [InlineData("getter-that-only-makes-a-lambda", false)]
    [InlineData("assigned-getter", false)]
    [InlineData("plain-getter", false)]
    public void ASelectionCannotBeHeldAcrossAMemberThatAwaits(string shape, bool refused)
    {
        var awaiting = HandBuiltModel.Block(FrameFragments.Return(AwaitedRead()));
        var plain = HandBuiltModel.Block(FrameFragments.Return(Make()));
        var getter = new Property("Now", f.Point, default) { DeclaringType = f.Box, Getter = new PropertyAccessor { Body = awaiting } };
        var written = new Property("Slot", f.Point, default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { Body = shape == "setter" ? plain : awaiting },
            Setter = new PropertyAccessor { Body = shape == "setter" ? awaiting : plain },
        };
        var drops = new TaskDropRegistry();
        var add = new Operator(OperatorKind.Plus, f.Point, [], default) { DeclaringType = f.Point };
        var build = new Constructor("Point", f.Point, [], default) { DeclaringType = f.Point };
        drops.RecordDrop(add);
        drops.RecordDrop(build);
        Expression argument = shape switch
        {
            "getter" => Read(getter),
            "member-getter" => new MemberAccessExpression(HandBuiltModel.Node(), Local("box", f.Box), "Now", f.Point, member: new PropertyResult(getter, f.Box, [])),
            "indexer" => new IndexExpression(HandBuiltModel.Node(), Local("box", f.Box), HandBuiltModel.Literal(f.Integer), f.Point)
            {
                Indexer = new Indexer(f.Point, [], default) { DeclaringType = f.Box, Getter = new PropertyAccessor { Body = awaiting } },
            },
            "getter-through-a-getter" => Read(Getting(FrameFragments.Return(Read(getter)))),
            "getter-through-a-method" => FrameFragments.Call(
                new Method("Relay", f.Point, [], new MemberModifiers { IsStatic = true }) { Body = HandBuiltModel.Block(FrameFragments.Return(Read(getter))) }, null, 0),
            "setter" or "assigned-getter" => FrameFragments.Assign(Read(written), Make()),
            "constructor" => new NewExpression(HandBuiltModel.Node(), f.Point, [], build, [], []),
            "operator" => new BinaryExpression(HandBuiltModel.Node(), Local("x"), BinaryOperatorKind.Add, Local("y"), f.Point) { Operator = add },
            "abstract-getter" => Read(new Property("Now", f.Point, default)
            {
                DeclaringType = new AbstractType("INow", "Probe", new Scope(null), null, null),
                Getter = new PropertyAccessor { Body = awaiting },
            }),
            "getter-that-only-makes-a-lambda" => Read(Getting(FrameFragments.Return(
                new LambdaExpression(HandBuiltModel.Node(), [], AwaitedRead(), null, false, Function(f.Point))))),
            _ => Read(Getting(FrameFragments.Return(Make()))),
        };
        var call = FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), Switch(f.Point, Local("a"), Local("b")), 0, argument);

        Assert.Equal(refused ? Awaited : null, ReferenceReceivers.Refused(call, Root(call, "method"), null, drops));
    }

    [Theory]
    [InlineData("ref-call", "method", Returned)]
    [InlineData("ref-call", "async-lambda", Returned)]
    [InlineData("ref-call", "lambda", null)]
    [InlineData("ref-property", "method", Returned)]
    [InlineData("ref-member-property", "method", Returned)]
    [InlineData("ref-indexer", "method", Returned)]
    [InlineData("field-of-a-ref-call", "method", Returned)]
    [InlineData("field-of-a-ref-call", "lambda", null)]
    [InlineData("span-element", "method", Spanned)]
    [InlineData("field-of-a-span-element", "method", Spanned)]
    [InlineData("field-of-an-object-from-a-ref-call", "method", null)]
    [InlineData("local", "method", null)]
    [InlineData("parameter", "method", null)]
    [InlineData("this", "method", null)]
    [InlineData("field", "method", null)]
    [InlineData("static-field", "method", null)]
    [InlineData("field-of-an-object", "method", null)]
    [InlineData("field-of-a-struct-field", "method", null)]
    [InlineData("array-element", "method", null)]
    public void AReferenceThatIsNotKeptCannotBeHeldAcrossAnAwait(string shape, string body, string? expected)
    {
        var call = FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), Receiver(shape), 0, AwaitedRead());

        Assert.Equal(expected, ReferenceReceivers.Refused(call, Root(call, body), null, new TaskDropRegistry()));
    }

    [Theory]
    [InlineData("default", "body", true)]
    [InlineData("default", "async-block", true)]
    [InlineData("default", "async-block-in-lambda", true)]
    [InlineData("default", "lift", false)]
    [InlineData("default", "local-function", false)]
    [InlineData("default", "async-lambda", false)]
    [InlineData("default", "async-block-in-async-lambda", false)]
    [InlineData("async-default", "body", false)]
    [InlineData("async-default", "async-block", false)]
    [InlineData("async-default", "lambda", true)]
    [InlineData("implementation", "body", false)]
    [InlineData("implementation", "async-block", false)]
    [InlineData("implementation", "async-block-in-lambda", true)]
    [InlineData("implementation", "lift-in-lambda", false)]
    [InlineData("implementation", "local-function-in-lambda", false)]
    [InlineData("implementation", "lambda-in-local-function", true)]
    public void AReferenceIsHeldAcrossAWaitThatBlocks(string member, string body, bool accepted)
    {
        foreach(var (shape, refused) in new[] { ("switch", Awaited), ("coalesce", Awaited), ("ref-call", Returned), ("span-element", Spanned) })
        {
            var call = FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), Receiver(shape), 0, AwaitedRead());

            Assert.Equal(accepted ? null : refused, ReferenceReceivers.Refused(call, Within(call, body), Member(member), new TaskDropRegistry()));
        }
    }

    [Fact]
    public void ASelectionWhoseOwnArmAwaitsIsRefusedWhereTheWaitBlocks()
    {
        var call = FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), Switch(f.Point, Local("a"), AwaitedRead()), 0);

        Assert.Equal(Awaited, ReferenceReceivers.Refused(call, FrameFragments.Run(call), Member("default"), new TaskDropRegistry()));
    }

    [Fact]
    public void AnAwaitThatEndsBeforeTheReferenceIsReturnedIsAccepted()
    {
        var share = new Method("Share", f.Point, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var call = FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), FrameFragments.Call(share, null, 0, AwaitedRead()), 0);

        Assert.Null(ReferenceReceivers.Refused(call, Root(call, "method"), null, new TaskDropRegistry()));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, "switch", Computed)]
    [InlineData(ByRefDirection.Ref, "coalesce", Computed)]
    [InlineData(ByRefDirection.Ref, "switch-of-values", null)]
    [InlineData(ByRefDirection.Ref, "call", null)]
    [InlineData(ByRefDirection.Ref, "local", null)]
    [InlineData(ByRefDirection.In, "switch", Computed)]
    [InlineData(ByRefDirection.In, "call", "the result of 'Make'")]
    [InlineData(ByRefDirection.In, "local", null)]
    [InlineData(ByRefDirection.None, "switch", null)]
    public void AnAcceptedReceiverThatMayBeAValueLendsATemporary(ByRefDirection direction, string shape, string? expected)
    {
        Assert.Equal(expected, ReferenceReceivers.Temporary(FrameFragments.Call(f.ClrExtension(direction), Receiver(shape), 0)));
    }

    private static PropertyReferenceExpression Read(Property property)
    {
        return new PropertyReferenceExpression(HandBuiltModel.Node(), property);
    }

    private Property Getting(Statement body)
    {
        return new Property("Outer", f.Point, default) { DeclaringType = f.Box, Getter = new PropertyAccessor { Body = HandBuiltModel.Block(body) } };
    }

    private InvocationExpression AwaitedRead()
    {
        var drop = new Method("Drop", f.Point, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task.Definition as MemberType };
        return FrameFragments.Call(drop, Local("pending", task), 0);
    }

    private object Root(InvocationExpression call, string body)
    {
        return body == "method"
            ? FrameFragments.Run(call)
            : new LambdaExpression(HandBuiltModel.Node(), [], call, null, false, Function(body == "lambda" ? f.Integer : task));
    }

    private object Within(Expression call, string body)
    {
        object node = call;
        foreach(var wrapper in body.Split("-in-"))
        {
            node = Nested(node, wrapper);
        }

        return node as Statement ?? FrameFragments.Run((Expression)node);
    }

    private object Nested(object inner, string wrapper)
    {
        var body = HandBuiltModel.Block(inner as Statement ?? FrameFragments.Run((Expression)inner));
        return wrapper switch
        {
            "body" => inner,
            "lambda" => new LambdaExpression(HandBuiltModel.Node(), [], null, body, false, Function(f.Integer)),
            "async-lambda" => new LambdaExpression(HandBuiltModel.Node(), [], null, body, true, Function(task)),
            "async-block" => new AsyncBlockExpression(HandBuiltModel.Node(), body, task, isValueTask: false),
            "lift" => new AsyncExpression(HandBuiltModel.Node(), (Expression)inner, task, isLift: true),
            "local-function" => new LocalFunctionStatement(new Method("Local", f.Integer, [], new MemberModifiers()) { Body = body }, []),
            _ => throw new ArgumentOutOfRangeException(nameof(wrapper), wrapper, null),
        };
    }

    private Method Member(string member)
    {
        return new Method("Go", f.Integer, [], new MemberModifiers { IsAsync = member == "async-default" })
        {
            DeclaringType = member == "implementation" ? f.Box : new AbstractType("IGo", "Probe", new Scope(null), null, null),
        };
    }

    private static string? Refused(InvocationExpression call)
    {
        return ReferenceReceivers.Refused(call, null, null, new TaskDropRegistry());
    }

    private string? Refused(Expression receiver)
    {
        return Refused(FrameFragments.Call(f.ClrExtension(ByRefDirection.Ref), receiver, 0));
    }

    private Expression Receiver(string shape)
    {
        var point = f.Point;
        var box = f.Box;
        var place = Field("Place", point, box);
        var optional = f.Model.Interner.GetOrCreateUnionType([point, f.Model.Type("Void")]);
        var level = HandBuiltModel.Enum("Level", f.Integer);
        var core = Field("Core", owned, engine);
        return shape switch
        {
            "local" => Local("a"),
            "ref-local" => FrameFragments.Ref(FrameFragments.Local("r", point, isRef: true)),
            "parameter" => FrameFragments.Ref(FrameFragments.Parameter("p", point)),
            "this" => new ThisExpression(HandBuiltModel.Node(), point),
            "field" => new FieldReferenceExpression(HandBuiltModel.Node(), place),
            "field-of-an-object" => FrameFragments.Member(Local("box", box), place),
            "field-of-a-struct-field" => Inner(FrameFragments.Member(Local("box", box), Field("Whole", outer, box))),
            "array-element" => Element(0),
            "ref-call" => Share(),
            "ref-property" => Property(isRef: true),
            "switch" => Switch(point, Local("a"), Local("b")),
            "switch-of-one-place" => Switch(point, Make(), Local("b")),
            "switch-of-this" => Switch(point, new ThisExpression(HandBuiltModel.Node(), point), Local("b")),
            "switch-of-array-elements" => Switch(point, Element(0), Element(1)),
            "switch-of-ref-calls" => Switch(point, Share(), Make()),
            "switch-of-readonly-fields" => Switch(point, new FieldReferenceExpression(HandBuiltModel.Node(), Field("Fixed", point, box, isReadonly: true)), Make()),
            "switch-of-an-assignment" => Switch(point, FrameFragments.Assign(Local("a"), Make()), Make()),
            "nested-switch" => Switch(point, Make(), Switch(point, Make(), Local("b"))),
            "cast-switch" => new CastExpression(HandBuiltModel.Node(), Switch(point, Local("a"), Local("b")), point, [], point),
            "coalesce" => Coalesce(Local("o", optional), Local("b")),
            "coalesce-of-one-place" => Coalesce(Local("o", optional), Make()),
            "coalesce-of-a-switch" => Coalesce(MakeOf("MakeOptional", optional), Switch(point, Local("a"), Make())),
            "switch-of-a-coalesce" => Switch(point, Coalesce(Local("o", optional), Make()), Make()),
            "coalesce-of-a-conditional-field" => Coalesce(
                new MemberAccessExpression(
                    HandBuiltModel.Node(), MakeOf("MakeBox", box), "Place", optional, isConditional: true, member: new FieldResult(place, box, [])), Make()),
            "switch-of-an-unresolved-name" => Switch(point, new UnresolvedExpression(HandBuiltModel.Node()), Make()),
            "owned-field-of-a-switch" => FrameFragments.Member(Switch(engine, Local("x", engine), Local("y", engine)), core),
            "coalesce-of-a-byte-place" => Coalesced(byteType, Local("narrow", byteType)),
            "coalesce-of-an-int-literal" => Coalesced(intType, HandBuiltModel.Literal(intType)),
            "coalesce-of-a-narrowed-literal" => Coalesced(byteType, HandBuiltModel.Literal(intType)),
            "coalesce-of-a-literal-of-other-sign" => Coalesced(uintType, HandBuiltModel.Literal(intType)),
            "coalesce-of-a-narrowed-switch" => Coalesced(byteType, Switch(intType, HandBuiltModel.Literal(intType), HandBuiltModel.Literal(intType))),
            "switch-of-a-narrowed-coalesce" => Switch(byteType, Coalesced(byteType, HandBuiltModel.Literal(intType)), Local("narrow", byteType)),
            "switch-of-a-narrowed-assignment" => Assigned(byteType, intType),
            "switch-of-a-widened-assignment" => Assigned(intType, byteType),
            "switch-of-a-narrowed-property-assignment" => Switch(byteType,
                FrameFragments.Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Small", byteType, default)), HandBuiltModel.Literal(intType)),
                Local("narrow", byteType)),
            "ref-member-property" => new MemberAccessExpression(
                HandBuiltModel.Node(), Local("box", box), "Current", point,
                member: new PropertyResult(new Property("Current", point, new MemberModifiers { IsRef = true }), box, [])),
            "ref-indexer" => new IndexExpression(HandBuiltModel.Node(), Local("box", box), HandBuiltModel.Literal(f.Integer), point)
            {
                Indexer = new Indexer(point, [], new MemberModifiers { IsRef = true }),
            },
            "field-of-a-ref-call" => Inner(FrameFragments.Call(new Method("ShareOuter", outer, [], new MemberModifiers { IsStatic = true, IsRef = true }), null, 0)),
            "field-of-an-object-from-a-ref-call" => FrameFragments.Member(
                FrameFragments.Call(new Method("ShareBox", box, [], new MemberModifiers { IsStatic = true, IsRef = true }), null, 0), place),
            "span-element" => f.Element(Local("s", f.Span)),
            "field-of-a-span-element" => Inner(new IndexExpression(HandBuiltModel.Node(), Local("s", f.Span), HandBuiltModel.Literal(f.Integer), outer)),
            "static-field" => FrameFragments.Member(Local("box", box), f.Shared),
            "call" => Make(),
            "property" => Property(isRef: false),
            "literal" => HandBuiltModel.Literal(point),
            "field-of-a-call" => Inner(MakeOf("MakeOuter", outer)),
            "assignment" => FrameFragments.Assign(Local("a"), Make()),
            "cast" => new CastExpression(HandBuiltModel.Node(), Local("a"), point, [], point),
            "switch-of-values" => Switch(point, Make(), HandBuiltModel.Literal(point)),
            "switch-of-properties" => Switch(point, Property(isRef: false), Property(isRef: false)),
            "nested-switch-of-values" => Switch(point, Make(), Switch(point, Make(), Make())),
            "coalesce-of-values" => Coalesce(MakeOf("MakeOptional", optional), Make()),
            "switch-of-enums" => Switch(level, Local("x", level), Local("y", level)),
            "switch-of-widened-places" => Switch(intType, Local("wide", intType), Local("narrow", byteType)),
            "coalesce-of-a-widened-switch" => new CoalesceExpression(
                HandBuiltModel.Node(), Local("o", f.Model.Interner.GetOrCreateUnionType([intType, f.Model.Type("Void")])),
                Switch(intType, Local("wide", intType), Local("narrow", byteType)), intType),
            "field-of-a-switch" => Inner(Switch(outer, Local("x", outer), Local("y", outer))),
            "owned-field-of-a-switch-of-values" => FrameFragments.Member(Switch(engine, MakeOf("MakeEngine", engine), MakeOf("MakeEngine", engine)), core),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };
    }

    private static Field Field(string name, IMistType type, MemberType owner, bool isReadonly = false)
    {
        return new Field(name, type, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = isReadonly }) { DeclaringType = owner };
    }

    private static InvocationExpression MakeOf(string name, IMistType type)
    {
        return FrameFragments.Call(new Method(name, type, [], new MemberModifiers { IsStatic = true }), null, 0);
    }

    private static SwitchExpression Switch(IMistType type, params Expression[] results)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(type),
            [.. results.Select(result => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, result))], type);
    }

    private CoalesceExpression Coalesce(Expression left, Expression right)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), left, right, f.Point);
    }

    private CoalesceExpression Coalesced(IMistType type, Expression right)
    {
        return new CoalesceExpression(HandBuiltModel.Node(), Local("o", f.Model.Interner.GetOrCreateUnionType([type, f.Model.Type("Void")])), right, type);
    }

    private SwitchExpression Assigned(IMistType target, IMistType value)
    {
        return Switch(target, FrameFragments.Assign(Local("z", target), HandBuiltModel.Literal(value)), Local("other", target));
    }

    private IMistType Function(IMistType result)
    {
        return f.Model.Interner.GetOrCreateFunctionType([], result);
    }

    private LocalReferenceExpression Local(string name, IMistType? type = null)
    {
        return FrameFragments.Ref(FrameFragments.Local(name, type ?? f.Point));
    }

    private MemberAccessExpression Inner(Expression holder)
    {
        return FrameFragments.Member(holder, Field("Inner", f.Point, outer));
    }

    private IndexExpression Element(long index)
    {
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type(WellKnownTypes.Array.Name), [f.Point, UnknownType.Instance]);
        return new IndexExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(array), HandBuiltModel.Literal(f.Integer, index), f.Point);
    }

    private InvocationExpression Make()
    {
        return MakeOf("Make", f.Point);
    }

    private InvocationExpression Share()
    {
        return FrameFragments.Call(new Method("Share", f.Point, [], new MemberModifiers { IsStatic = true, IsRef = true }), null, 0);
    }

    private PropertyReferenceExpression Property(bool isRef)
    {
        return new PropertyReferenceExpression(HandBuiltModel.Node(), new Property("Current", f.Point, new MemberModifiers { IsRef = isRef }));
    }
}