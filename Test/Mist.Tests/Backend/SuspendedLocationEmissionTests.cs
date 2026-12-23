using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SuspendedLocationEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("local", "x")]
    [InlineData("parameter", "p")]
    [InlineData("element", "items[7]")]
    [InlineData("assignment", "x = 7")]
    [InlineData("compound", "x += 7")]
    [InlineData("coalesce", "maybe ?? 7")]
    public void AValueArgumentIsEvaluatedBeforeTheAwaitAndLentAfterIt(string shape, string value)
    {
        var x = f.Local("x", f.Int32);
        var seven = HandBuiltModel.Literal(f.Int32, 7L);
        var node = HandBuiltModel.Node();
        Expression argument = shape switch
        {
            "local" => Ref(x),
            "parameter" => Ref(new Parameter("p", f.Int32)),
            "element" => new IndexExpression(node, Ref(f.Local("items", SizedSequenceTypes.ArrayOf(f.Int32, null))), seven, f.Int32),
            "assignment" => Assign(x, seven),
            "compound" => new CompoundAssignmentExpression(node, Ref(x), BinaryOperatorKind.Add, seven, f.Int32, null, IncrementForm.None),
            "coalesce" => new CoalesceExpression(node, Ref(f.Local("maybe", f.Optional(f.Int32))), seven, f.Int32),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Equal($"ref (new int[] {{ {value} }})[0], await pending", Emit(argument));
    }

    [Theory]
    [InlineData(false, "ref (new int[] { x })[0], 9")]
    [InlineData(true, "ref (new int[] { x })[0], x = 9")]
    public void ASubsequentAssignmentCannotChangeTheEarlierArgument(bool overwrite, string expected)
    {
        var x = f.Local("x", f.Int32);
        var nine = HandBuiltModel.Literal(f.Int32, 9L);
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([Ref(x), overwrite ? Assign(x, nine) : nine],
            [first, new Parameter("second", f.Int32)], [f.Int32, f.Int32], writer, new DiagnosticBag());

        Assert.Equal(expected, writer.ToString());
    }

    [Theory]
    [InlineData(false, "ref gauge, await pending")]
    [InlineData(true, "await pending;\nref gauge, Standard.Void.Instance")]
    public void AMutableStructStillLendsItsLocalAfterLaterEffects(bool unit, string expected)
    {
        var argument = Ref(f.Local("gauge", LendingConventionTests.Type("owned struct")));

        Assert.Equal(expected, Emit(argument, unit));
    }

    [Fact]
    public void AnInitializerEvaluatesTheBorrowAndAwaitAfterConstruction()
    {
        var node = HandBuiltModel.Node();
        var update = Assign(f.Local("x", f.Int32), f.Call(f.Risky));
        var entry = new ObjectInitializerAssignment(node, "Ready", Check(update), f.Boolean);
        var creation = new NewExpression(node, f.Box, [], null, [entry], []);

        var emitted = EmitReturn(creation);

        Assert.Equal("return new Box() { Ready = Sink.Check(ref (new int[] { x = Sink.Risky() })[0], await pending) };", emitted.Trim());
    }

    [Fact]
    public void AnInitializerSavesTheAssignedValueAtItsOwnEntry()
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("owned struct");
        var update = Assign(f.Local("g", type), new NewExpression(node, type, [], null, [], []));
        var first = new ObjectInitializerAssignment(node, "Number", f.Call(f.Risky), f.Int32);
        var second = new ObjectInitializerAssignment(node, "Ready", Check(update), f.Boolean);
        var creation = new NewExpression(node, f.Box, [], null, [first, second], []);

        var emitted = EmitReturn(creation);

        Assert.Matches(@"(?s)Task<bool> (\w+)\(\).*Gauge (\w+) = g = new Gauge\(\);.*int (\w+) = await pending;.*return Sink.Check\(ref \2, \3\);.*return new Box\(\) \{ Number = Sink.Risky\(\), Ready = \(await \1\(\)\) \};", emitted);
    }

    [Fact]
    public void AClassTemporaryRegistersItsReleaseInsideTheArgument()
    {
        var made = f.Call(f.Make);
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        var held = LifetimeLowering.Hold(made, new CSharpWriter());

        var emitted = Emit(made);

        Assert.Equal($"ref (new Token[] {{ MistOwnership.Taken({held.Temp} = Sink.Make(), ref {held.Flag}) }})[0], await pending", emitted);
    }

    [Theory]
    [InlineData(false, 1, false, "ref MistOwnership.Lent(ref held, new Ticket(), ref owed).Inner, 0")]
    [InlineData(false, 2, false, "ref MistOwnership.Lent(ref held, new Ticket(), ref owed).Inner.Inner, 0")]
    [InlineData(true, 1, false, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nref held.Inner, __e1")]
    [InlineData(true, 2, false, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nref held.Inner.Inner, __e1")]
    [InlineData(false, 1, true, "ref MistOwnership.Lent(ref held, ((Ticket)(new Ticket())), ref owed).Inner, 0")]
    [InlineData(true, 1, true, "_ = MistOwnership.Taken(held = ((Ticket)(new Ticket())), ref owed);\nint __e1 = await pending;\nref held.Inner, __e1")]
    public void AFieldOfAHeldStructIsLentFromTheStorageThatHoldsIt(bool awaitSecond, int depth, bool cast, string expected)
    {
        var type = LendingConventionTests.Type("linear struct");
        var owner = cast ? Converted(Fresh(type), "cast") : Fresh(type);
        var field = new Field("Inner", type, OwnershipKind.Owned, default) { DeclaringType = (MemberType)type };
        var argument = owner;
        for(var i = 0; i < depth; i++)
        {
            argument = new MemberAccessExpression(HandBuiltModel.Node(), argument, field.Name, type, member: new FieldResult(field, type, []));
        }

        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(owner, "held", "owed");

        Assert.Equal(expected, Emit(argument, awaitSecond: awaitSecond));
    }

    [Theory]
    [InlineData("linear struct", false, false, @"ref (__e\d+)\.Value\.StoredTicket, 0$")]
    [InlineData("linear struct", false, true, @"ref (__e\d+)\.Value\.StoredTicket\.Inner, 0$")]
    [InlineData("linear struct", true, false, @"int (__e\d+) = await pending;\nref (__e\d+)\.Value\.StoredTicket, \1$")]
    [InlineData("linear struct", true, true, @"int (__e\d+) = await pending;\nref (__e\d+)\.Value\.StoredTicket\.Inner, \1$")]
    [InlineData("linear class", false, false, @"ref \(new Seal\[\] \{ __e\d+\.Value\.AsSeal \}\)\[0\], 0$")]
    public void APropagatedPayloadIsLentFromTheBoxItsResultKeeps(string shape, bool awaitSecond, bool ofField, string expected)
    {
        var shapes = new ResultModel(projected: true);
        var type = LendingConventionTests.Type(shape);
        var result = shapes.Result(type, shapes.Text);
        Expression argument = shapes.Propagate(Ref(f.Local("r", result)), result);

        Assert.Matches(expected, Emit(ofField ? InnerOf(argument) : argument, awaitSecond: awaitSecond));
    }

    [Theory]
    [InlineData(false, @"^ref \(.*\? ref MistOwnership\.Lent\(ref left, new Ticket\(\), ref leftOwed\) : .*ref MistOwnership\.Lent\(ref right, new Ticket\(\), ref rightOwed\).*\)\.Inner, 0$")]
    [InlineData(true, @"(?s)Taken\(left = new Ticket\(\), ref leftOwed\);.*Taken\(right = new Ticket\(\), ref rightOwed\);.*int (__e\d+) = await pending;\nref \(.*ref left.*ref right.*\)\.Inner, \1$")]
    public void AFieldOfASelectedTemporaryIsLentFromTheStorageThatHoldsTheSelection(bool awaitSecond, string expected)
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("linear struct");
        var (left, right) = (Fresh(type), Fresh(type));
        var choice = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, left),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, right),
        ], type);
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(left, "left", "leftOwed");
        LifetimeLowering.AdoptLent(right, "right", "rightOwed");

        Assert.Matches(expected, Emit(InnerOf(choice), awaitSecond: awaitSecond));
    }

    [Fact]
    public void AnAssignmentSavesItsResultBeforeTheAwaitWithoutReopeningTheElement()
    {
        var element = Element();
        var node = HandBuiltModel.Node();
        var update = new AssignmentExpression(node, element, new NewExpression(node, element.Type, [], null, [], []), element.Type);

        var emitted = Emit(update);

        Assert.Equal("Gauge __e1 = MistǀReceiver<Gauge>.RebindElement(items, Sink.Risky(), new Gauge());\nint __e2 = await pending;\nref __e1, __e2", emitted);
    }

    [Theory]
    [InlineData(true, "ref (MistOwnership.PresentPayload(ref (new Gauge?[] { maybe?.Field })[0]) is { IsEmpty: false } __e1 ? ref __e1[0] : ref fallback), 0")]
    [InlineData(false, "ref (maybe is { } __e1 ? ref __e1.Field : ref fallback), 0")]
    public void AConditionalFieldLendsWritableStorageOrItsPrivateValue(bool readOnly, string expected)
    {
        var argument = ConditionalField(readOnly);

        Assert.Equal(expected, Emit(argument, awaitSecond: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConditionalFieldSelectionBeforeAwaitRequiresARewrite(bool readOnly)
    {
        var argument = ConditionalField(readOnly);

        _ = Emit(argument, refused: true);
    }

    [Fact]
    public void AnUnchangedLocalOptionalLendsItsSelectedLocationAcrossAwait()
    {
        var type = LendingConventionTests.Type("owned struct");
        var maybe = f.Local("maybe", f.Optional(type));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), Ref(maybe), Ref(f.Local("fallback", type)), type);

        Assert.Equal("bool __e1 = maybe.HasValue;\nint __e2 = await pending;\nref (__e1 ? ref MistOwnership.PresentPayload(ref maybe)[0] : ref fallback), __e2", Emit(argument));
    }

    [Fact]
    public void ALinearCoalesceTestsPresenceBeforeAwaitAndLendsTheSelectedLocation()
    {
        var type = LendingConventionTests.Type("linear struct");
        var maybe = Ref(f.Local("maybe", f.Optional(type)));
        var fallback = Ref(f.Local("fallback", type));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), maybe, fallback, type);

        var emitted = Emit(argument);

        Assert.Matches(@"(?s)if \(.*maybe.*\).*await pending;\s*ref \(.*GetValueRefOrDefaultRef\(in maybe\).* : ref fallback\)", emitted);
        Assert.Equal(2, emitted.Split("if (").Length);
    }

    [Fact]
    public void ALinearConditionalFieldLendsThroughTheReceiverSavedBeforeAwait()
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("linear struct");
        var field = new Field("Field", type, default, default) { DeclaringType = f.Holder };
        var getHolder = new Method("GetHolder", f.Optional(f.Holder), [], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var access = new MemberAccessExpression(node, f.Call(getHolder), field.Name, f.Optional(type),
            isConditional: true, member: new FieldResult(field, f.Holder, []));
        var argument = new CoalesceExpression(node, access, Ref(f.Local("fallback", type)), type);

        var emitted = Emit(argument);

        Assert.Matches(@"(?s)(\w+) = Sink\.GetHolder\(\);\s*if \(\1 is not null\).*await pending;\s*ref \(.*ref \1!\.Field : ref fallback\)", emitted);
        Assert.Equal(2, emitted.Split("Sink.GetHolder()").Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALinearSwitchCapturesOnlyTheChosenLocationBeforeAwait(bool nested)
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("linear struct");
        var items = Ref(f.Local("items", SizedSequenceTypes.ArrayOf(type, null)));
        var element = new IndexExpression(node, items, f.Call(f.Risky), type);
        Expression selected = nested ? new CoalesceExpression(node, Ref(f.Local("maybe", f.Optional(type))), element, type) : element;
        var argument = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, selected),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(f.Local("other", type))),
        ], type);

        var emitted = Emit(argument);

        Assert.Matches(@"(?s)switch \(flag\).*case true:.*Capture\(items, Sink\.Risky\(\)\).*await pending;\s*ref \(.*\.Array\[.*\.Index\]\)? : ref other\)", emitted);
        if(nested)
        {
            Assert.Matches(@"(?s)int (\w+) = 0;.*case true:.*if \(maybe is not null\).*await pending;\s*ref \(.*ref \(\1 == 0 \? ref .*GetValueRefOrDefaultRef\(in maybe\)", emitted);
        }

        Assert.Equal(2, emitted.Split("Sink.Risky()").Length);
    }

    [Theory]
    [InlineData(false, "maybe ?? await pending")]
    [InlineData(true, "flag switch { var _ => maybe ?? await pending }")]
    public void AnAwaitedFallbackKeepsThePresenceTestInsideTheValueExpression(bool nested, string selection)
    {
        var type = LendingConventionTests.Type("owned struct");
        var maybe = Ref(f.Local("maybe", f.Optional(type)));
        var fallback = Drop(f.Local("pending", f.ValueTaskOf(type)));
        var node = HandBuiltModel.Node();
        Expression argument = new CoalesceExpression(node, maybe, fallback, type);
        if(nested)
        {
            var arm = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, argument);
            argument = new SwitchExpression(node, f.Condition(), [arm], type);
        }

        Assert.Equal($"Gauge __e1 = {selection};\nref __e1, 0", Emit(argument, awaitSecond: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWriteInTheAwaitedArgumentPreventsReacquiringThePayload(bool clear)
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("owned struct");
        var maybe = f.Local("maybe", f.Optional(type));
        var argument = new CoalesceExpression(node, Ref(maybe), Ref(f.Local("fallback", type)), type);
        var later = new Method("Later", f.ValueTaskOf(f.Int32), [new Parameter("updated", maybe.Type)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };
        var update = Assign(maybe, clear ? new VoidLiteralExpression(node, VoidReading.Absence, maybe.Type) : Ref(f.Local("replacement", maybe.Type)));

        _ = Emit(argument, secondArgument: DropOf(f.Call(later, update)), refused: true);
    }

    [Theory]
    [InlineData("static")]
    [InlineData("instance")]
    [InlineData("element")]
    public void ASharedOptionalSelectionCannotBeReacquiredAfterTheAwait(string storage)
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("owned struct");
        var optional = f.Optional(type);
        var field = new Field("Maybe", optional, default, new MemberModifiers { IsStatic = storage == "static" })
        { DeclaringType = storage == "static" ? f.Sink : f.Box };
        Expression source = storage switch
        {
            "static" => Ref(field),
            "instance" => new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), field.Name, optional,
                member: new FieldResult(field, f.Box, [])),
            "element" => new IndexExpression(node, Ref(f.Local("items", SizedSequenceTypes.ArrayOf(optional, null))), f.Call(f.Risky), optional),
            _ => throw new ArgumentOutOfRangeException(nameof(storage)),
        };
        var argument = new CoalesceExpression(node, source, Ref(f.Local("fallback", type)), type);
        var later = new Method("Later", f.ValueTaskOf(f.Int32), [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };

        _ = Emit(argument, secondArgument: DropOf(f.Call(later)), refused: true);
    }

    [Fact]
    public void PassingTheCarrierByRefCanReplaceItsPayloadBeforeTheAwait()
    {
        var type = LendingConventionTests.Type("owned struct");
        var maybe = f.Local("maybe", f.Optional(type));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), Ref(maybe), Ref(f.Local("fallback", type)), type);
        var slot = new Parameter("slot", maybe.Type, new ParameterModifier(false, true, default, ByRefDirection.Ref));
        var replace = new Method("Replace", f.Int32, [slot], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var later = new Method("Later", f.ValueTaskOf(f.Int32), [new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Sink };

        _ = Emit(argument, secondArgument: DropOf(f.Call(later, f.Call(replace, Ref(maybe)))), refused: true);
    }

    [Fact]
    public void ACapturedWriteCanReplaceALocalPayloadDuringSuspension()
    {
        var type = LendingConventionTests.Type("owned struct");
        var maybe = f.Local("maybe", f.Optional(type));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), Ref(maybe), Ref(f.Local("fallback", type)), type);
        var replace = f.Lambda(HandBuiltModel.Block(Run(Assign(maybe, Ref(f.Local("replacement", maybe.Type))))));
        using var scope = UnitHoisting.Enter(HandBuiltModel.Block(Run(replace)));

        _ = Emit(argument, refused: true);
    }

    [Fact]
    public void AComputedFallbackIndexCannotBeReacquiredAfterTheAwait()
    {
        var element = Element();
        var maybe = Ref(f.Local("maybe", f.Optional(element.Type)));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), maybe, element, element.Type);

        _ = Emit(argument, refused: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASwitchCapturesTheSelectedArrayAndIndexBeforeAwait(bool unit)
    {
        var node = HandBuiltModel.Node();
        var element = Element();
        var argument = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, element),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, new NewExpression(node, element.Type, [], null, [], [])),
        ], element.Type);

        var emitted = Emit(argument, unit);

        Assert.Matches(@"(?s)flag.*Capture\(items, Sink\.Risky\(\)\).*await pending;\s*ref __e\d+\.Member", emitted);
        Assert.Equal(2, emitted.Split("Sink.Risky()").Length);
    }

    [Fact]
    public void AGuardPreparesItsBorrowOnlyAfterMatchingAndBreaksToTheNextArmOnFailure()
    {
        var node = HandBuiltModel.Node();
        var x = f.Local("x", f.Int32);
        var pattern = new ComparisonPattern(node, f.Int32, ComparisonKind.Equal, HandBuiltModel.Literal(f.Int32, 1));
        var guard = Check(Assign(x, HandBuiltModel.Literal(f.Int32, 7)));
        var choice = new SwitchExpression(node, f.Call(f.Risky),
        [
            new SwitchArm(node, pattern, guard, Ref(x)),
            new SwitchArm(node, new CatchAllPattern(node, f.Int32, null), null, HandBuiltModel.Literal(f.Int32, 0)),
        ], f.Int32);

        var emitted = EmitReturn(choice);

        Assert.Equal(2, emitted.Split("Sink.Risky()").Length);
        Assert.Contains("1 when new bool?(true).GetValueOrDefault() && Sink.Check(ref (new int[] { x = 7 })[0], await pending) => x, var _ => 0", emitted);
    }

    [Fact]
    public void AGuardBindingRemainsAssignedInTheNextLinkAndTheResult()
    {
        var node = HandBuiltModel.Node();
        var binding = f.Local("n", f.Int32);
        var test = f.Is(Ref(f.Local("input", f.Int32)), binding);
        var check = Check(Assign(f.Local("x", f.Int32), Ref(binding)));
        var guard = new BinaryExpression(node, test, BinaryOperatorKind.LogicalAnd, check, f.Boolean);
        var choice = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), guard, Ref(binding)),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, HandBuiltModel.Literal(f.Int32, 0)),
        ], f.Int32);

        var emitted = EmitReturn(choice);

        Assert.Contains("when new bool?(true).GetValueOrDefault() && input is int n && Sink.Check(ref (new int[] { x = n })[0], await pending) => n", emitted);
    }

    [Fact]
    public void ASequencedGuardAndItsResultUseTheSameBorrowedPatternStorage()
    {
        var node = HandBuiltModel.Node();
        var element = Element();
        var binding = f.Local("e", element.Type, OwnershipKind.Borrowed);
        var pattern = new TypeTestPattern(node, element.Type, binding);
        var guard = Check(Assign(f.Local("x", f.Int32), new MemberAccessExpression(node, Ref(binding), "Value", f.Int32)));
        var read = new MemberAccessExpression(node, Ref(binding), "Value", f.Int32);
        var choice = new SwitchExpression(node, element,
        [
            new SwitchArm(node, pattern, guard, read),
            new SwitchArm(node, new CatchAllPattern(node, element.Type, null), null, HandBuiltModel.Literal(f.Int32, 0)),
        ], f.Int32);

        var emitted = EmitReturn(choice);

        Assert.Equal(2, emitted.Split("Sink.Risky()").Length);
        Assert.Matches(@"(?s)Gauge _.*x = (\w+\.Item1\[\w+\.Item2\])\.Value.*await pending.*=> \1\.Value", emitted);
    }

    [Fact]
    public void AConditionalCallPreparesItsArgumentsOnlyForAPresentReceiver()
    {
        var node = HandBuiltModel.Node();
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var method = new Method("Show", f.Void, [first, new Parameter("second", f.Int32)], default) { DeclaringType = f.Box };
        var receiver = Ref(f.Local("box", f.Optional(f.Box)));
        var access = new MemberAccessExpression(node, receiver, method.Name, f.Void, isConditional: true);
        var update = Assign(f.Local("x", f.Int32), f.Call(f.Risky));
        var call = new InvocationExpression(node, access, [update, Drop(f.Local("pending", f.Task))], f.Void, method, [f.Int32, f.Int32]);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, null, writer, new DiagnosticBag());

        Assert.Equal("box?.Show(ref (new int[] { x = Sink.Risky() })[0], await pending);", writer.ToString().Trim());
    }

    [Theory]
    [InlineData("property", "assigned", true, true)]
    [InlineData("property", "compounded", true, true)]
    [InlineData("property", "coalesced", true, true)]
    [InlineData("indexer", "assigned", true, true)]
    [InlineData("property", "assigned", false, false)]
    [InlineData("a property with a setter", "assigned", true, false)]
    [InlineData("method", "assigned", true, true)]
    [InlineData("method", "compounded", true, true)]
    [InlineData("method", "coalesced", true, true)]
    [InlineData("method", "assigned", false, false)]
    [InlineData("method", "assigned after an await ahead", true, true)]
    [InlineData("field of a method", "assigned", true, true)]
    [InlineData("field of a method", "compounded", true, true)]
    [InlineData("field of a method", "assigned after an await ahead", true, true)]
    [InlineData("field of a method", "assigned", false, false)]
    [InlineData("field of a method that returns a class", "assigned", true, false)]
    public void AnAwaitedValueIsNotWrittenThroughAReferenceAMemberReturns(string member, string form, bool awaited, bool refused)
    {
        var node = HandBuiltModel.Node();
        IMistType type = form == "coalesced" ? f.Optional(f.Int32) : f.Int32;
        var modifiers = new MemberModifiers { IsRef = member != "a property with a setter" };
        var getter = new PropertyAccessor { IsAuto = true };
        var box = Ref(f.Local("box", f.Box));
        var property = new Property("Slot", type, modifiers) { DeclaringType = f.Box, Getter = getter, Setter = modifiers.IsRef ? null : getter };
        var returning = new Method("Slot", type, [], modifiers) { DeclaringType = f.Box };
        Expression target = member switch
        {
            "indexer" => new IndexExpression(HandBuiltModel.Node(37), box, HandBuiltModel.Literal(f.Int32, 0L), type) { Indexer = new Indexer(type, [new Parameter("i", f.Int32)], modifiers) { DeclaringType = f.Box, Getter = getter } },
            "method" => new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, box, returning.Name, type), [], type, returning, []),
            "field of a method" => FieldOfReturned(HandBuiltModel.Struct("Pair")),
            "field of a method that returns a class" => FieldOfReturned(f.Box),
            _ => new MemberAccessExpression(HandBuiltModel.Node(37), box, property.Name, type, member: new PropertyResult(property, f.Box, [])),
        };
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        var pick = new Method("Pick", f.Int32, [new Parameter("u", unit)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression value = form == "assigned after an await ahead" ? f.Call(pick, Drop(f.Local("pending", f.ValueTaskOf(unit))))
            : awaited ? Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 7L);
        Expression write = form == "compounded"
            ? new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, type, null, IncrementForm.None)
            : new AssignmentExpression(node, target, value, type, form == "coalesced");
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(write, null, new CSharpWriter(), diagnostics);

        var findings = diagnostics.ToImmutableArray();
        Assert.Equal(refused ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [InlineData(false, "", "await pending;\nbox.Slot() = Sink.Pick(Standard.Void.Instance, other);")]
    [InlineData(true, "", "var __e1 = box.Slot();\nawait pending;\nbox.Slot() = (__e1 += Sink.Pick(Standard.Void.Instance, other));")]
    [InlineData(false, "awaits in place", "int __e1 = await pending;\nbox.Slot() = __e1;")]
    [InlineData(true, "awaits in place", "var __e1 = box.Slot();\nint __e2 = await pending;\nbox.Slot() = (__e1 += __e2);")]
    [InlineData(false, "awaits in an argument", "int __e1 = await pending;\nbox.Slot() = Sink.Pick(__e1, other);")]
    [InlineData(false, "runs code", null)]
    [InlineData(true, "runs code", null)]
    [InlineData(false, "is dispatched", null)]
    [InlineData(false, "has its receiver replaced", null)]
    public void AMethodThatOnlyNamesAPlaceFindsItAgainAfterAnAwaitAhead(bool compounded, string otherwise, string? expected)
    {
        var node = HandBuiltModel.Node();
        var local = f.Local("box", f.Box);
        var field = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var place = new FieldReferenceExpression(node, field);
        var returned = new ReturnStatement(place, f.Int32, isRef: true);
        MemberType declaring = otherwise == "is dispatched" ? new AbstractType("IBox", "", null, null, null) : f.Box;
        var slot = new Method("Slot", f.Int32, [], new MemberModifiers { IsRef = true })
        {
            DeclaringType = declaring,
            Body = otherwise == "runs code" ? HandBuiltModel.Block(Run(f.Call(f.Risky)), returned) : HandBuiltModel.Block(returned),
        };
        var target = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, Ref(local), slot.Name, f.Int32), [], f.Int32, slot, []);
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        IMistType awaited = otherwise.StartsWith("awaits", StringComparison.Ordinal) ? f.Int32 : unit;
        var pick = new Method("Pick", f.Int32, [new Parameter("u", awaited), new Parameter("b", f.Box)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var other = Ref(f.Local("other", f.Box));
        var pending = Drop(f.Local("pending", f.ValueTaskOf(awaited)));
        var value = otherwise == "awaits in place" ? pending : f.Call(pick, pending, otherwise == "has its receiver replaced" ? Assign(local, other) : other);
        Expression write = compounded
            ? new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None)
            : new AssignmentExpression(node, target, value, f.Int32);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(write, null, writer, diagnostics);

        if(expected is null)
        {
            Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
            return;
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, writer.ToString().ReplaceLineEndings("\n").Trim());
    }

    [Theory]
    [InlineData("method", false, "replaced", true)]
    [InlineData("method", true, "replaced", true)]
    [InlineData("property", false, "replaced", true)]
    [InlineData("property", true, "replaced", true)]
    [InlineData("indexer", false, "replaced", true)]
    [InlineData("indexer", true, "replaced", true)]
    [InlineData("method", false, "left alone", false)]
    [InlineData("property", false, "left alone", true)]
    [InlineData("property", false, "readonly", false)]
    public void APlaceInAnObjectTheValueMayReplaceIsNotFoundAgain(string member, bool compounded, string owner, bool refused)
    {
        var node = HandBuiltModel.Node();
        var held = new Field("Held", f.Holder, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = owner == "readonly" }) { DeclaringType = f.Box };
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = f.Holder };
        var place = new MemberAccessExpression(node, Ref(held), count.Name, f.Int32, member: new FieldResult(count, f.Holder, []));
        var modifiers = new MemberModifiers { IsRef = true };
        var body = HandBuiltModel.Block(new ReturnStatement(place, f.Int32, isRef: true));
        var getter = new PropertyAccessor { Body = body };
        var slot = new Method("Slot", f.Int32, [], modifiers) { DeclaringType = f.Box, Body = body };
        var property = new Property("Slot", f.Int32, modifiers) { DeclaringType = f.Box, Getter = getter };
        var box = Ref(f.Local("box", f.Box));
        Expression target = member switch
        {
            "method" => new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, box, slot.Name, f.Int32), [], f.Int32, slot, []),
            "indexer" => new IndexExpression(HandBuiltModel.Node(37), box, HandBuiltModel.Literal(f.Int32, 0L), f.Int32) { Indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], modifiers) { DeclaringType = f.Box, Getter = getter } },
            _ => new MemberAccessExpression(HandBuiltModel.Node(37), box, property.Name, f.Int32, member: new PropertyResult(property, f.Box, [])),
        };
        var swap = new Method("Swap", f.Int32, [], default)
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block([.. owner == "replaced" ? [Run(Store(held, Made(f.Holder)))] : Array.Empty<Statement>(), Return(HandBuiltModel.Literal(f.Int32, 5L))]),
        };
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        var pick = new Method("Pick", f.Int32, [new Parameter("u", unit), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var swapped = new InvocationExpression(node, new MemberAccessExpression(node, box, swap.Name, f.Int32), [], f.Int32, swap, []);
        var value = f.Call(pick, Drop(f.Local("pending", f.ValueTaskOf(unit))), swapped);
        Expression write = compounded
            ? new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, value, f.Int32, null, IncrementForm.None)
            : new AssignmentExpression(node, target, value, f.Int32);
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(write, null, new CSharpWriter(), diagnostics);

        var findings = diagnostics.ToImmutableArray();
        Assert.Equal(refused ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    [Theory]
    [InlineData("ref before the await", true)]
    [InlineData("ref readonly before the await", true)]
    [InlineData("field by ref before the await", true)]
    [InlineData("constructor argument before the await", true)]
    [InlineData("ref before an await that runs ahead", true)]
    [InlineData("ref after the await", false)]
    [InlineData("by value before the await", false)]
    [InlineData("ref with nothing awaited", false)]
    public void AReturnedReferenceIsNotLentAcrossALaterAwaitedArgument(string form, bool refused)
    {
        var field = FieldOfReturned(HandBuiltModel.Struct("Pair"));
        var box = new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("box", f.Box)), "Count", f.Int32);
        var count = new Method("Count", f.Int32, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        Expression lent = form.StartsWith("field") ? field : new InvocationExpression(HandBuiltModel.Node(37), box, [], f.Int32, count, []);
        var isReadonly = form.StartsWith("ref readonly");
        var slot = new Parameter("slot", f.Int32, form.StartsWith("by value") ? default
            : new ParameterModifier(isReadonly, true, default, isReadonly ? ByRefDirection.In : ByRefDirection.Ref));
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        IMistType awaited = form.EndsWith("runs ahead") ? unit : f.Int32;
        var other = new Parameter("other", awaited);
        Expression pending = form.EndsWith("nothing awaited") ? HandBuiltModel.Literal(f.Int32, 5L) : Drop(f.Local("pending", f.ValueTaskOf(awaited)));
        var isLast = form.StartsWith("ref after");
        List<Parameter> parameters = isLast ? [other, slot] : [slot, other];
        List<Expression> arguments = isLast ? [pending, lent] : [lent, pending];
        var put = new Method("Put", f.Int32, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        Expression call = form.StartsWith("constructor")
            ? new NewExpression(HandBuiltModel.Node(), f.Box, arguments, new Constructor("Box", f.Box, parameters, default) { DeclaringType = f.Box }, [], [])
            : f.Call(put, [.. arguments]);
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, "return ", new CSharpWriter(), diagnostics);

        var findings = diagnostics.ToImmutableArray();
        Assert.Equal(refused ? [BackendDiagnostics.LentLocationInAsync.Number] : [], findings.Select(finding => finding.Number));
        Assert.All(findings, finding => Assert.Equal(37, Assert.IsType<SourceRange>(finding.Location).Offset));
    }

    private MemberAccessExpression FieldOfReturned(MemberType holder)
    {
        var node = HandBuiltModel.Node();
        var slot = new Method("Slot", holder, [], new MemberModifiers { IsRef = true }) { DeclaringType = f.Box };
        var returned = new InvocationExpression(HandBuiltModel.Node(37), new MemberAccessExpression(node, Ref(f.Local("box", f.Box)), slot.Name, holder), [], holder, slot, []);
        var field = new Field("Left", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        return new MemberAccessExpression(node, returned, field.Name, f.Int32, member: new FieldResult(field, holder, []));
    }

    private static MemberAccessExpression InnerOf(Expression owner)
    {
        var field = new Field("Inner", owner.Type, OwnershipKind.Owned, default) { DeclaringType = (MemberType)owner.Type };
        return new MemberAccessExpression(HandBuiltModel.Node(), owner, field.Name, owner.Type, member: new FieldResult(field, owner.Type, []));
    }

    private InvocationExpression Check(Expression argument)
    {
        var node = HandBuiltModel.Node();
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var method = new Method("Check", f.Boolean, [first, new Parameter("second", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var access = new MemberAccessExpression(node, new TypeReferenceExpression(node, f.Sink), method.Name, f.Boolean);
        return new InvocationExpression(node, access, [argument, Drop(f.Local("pending", f.ValueTaskOf(f.Int32)))], f.Boolean, method, [argument.Type, f.Int32]);
    }

    private static string EmitReturn(Expression expression)
    {
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(expression, "return ", writer, new DiagnosticBag());
        return writer.ToString();
    }

    private IndexExpression Element()
    {
        var type = LendingConventionTests.Type("owned struct");
        var items = Ref(f.Local("items", SizedSequenceTypes.ArrayOf(type, null)));
        return new IndexExpression(HandBuiltModel.Node(), items, f.Call(f.Risky), type);
    }

    private CoalesceExpression ConditionalField(bool readOnly)
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("owned struct");
        var field = new Field("Field", type, default, new MemberModifiers { IsReadonly = readOnly }) { DeclaringType = f.Box };
        var receiver = Ref(f.Local("maybe", f.Optional(f.Box)));
        var access = new MemberAccessExpression(node, receiver, field.Name, f.Optional(type),
            isConditional: true, member: new FieldResult(field, f.Box, []));
        return new CoalesceExpression(node, access, Ref(f.Local("fallback", type)), type);
    }

    private string Emit(Expression argument, bool unit = false, bool awaitSecond = true, Expression? secondArgument = null, bool refused = false)
    {
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var second = new Parameter("second", unit ? new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() } : f.Int32);
        Parameter[] parameters = [first, second];
        secondArgument ??= awaitSecond ? Drop(f.Local("pending", f.ValueTaskOf(second.Type))) : HandBuiltModel.Literal(f.Int32, 0L);
        Expression[] arguments = [argument, secondArgument];
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        using var plan = BodyEmitter.EmitHoisted(UnitHoisting.Plan(arguments, parameters), writer, diagnostics);
        BodyEmitter.EmitArguments(arguments, parameters, [argument.Type, second.Type], writer, diagnostics);
        if(refused)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, diagnostic.Number);
            Assert.Equal(new EnumValue("its selected lender cannot be reacquired after suspension. Evaluate the selector and later arguments in their original order, then borrow the lender in the selected branch"),
                diagnostic.Arguments[1]);
        }
        else
        {
            Assert.Empty(diagnostics.ToImmutableArray());
        }

        return writer.ToString().ReplaceLineEndings("\n");
    }
}