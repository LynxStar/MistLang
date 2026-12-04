using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LentLocationEmissionTests
{
    [Theory]
    [InlineData("linear struct", "borrowed", "scoped ref Ticket p", "ref value")]
    [InlineData("linear type parameter", "borrowed", "scoped ref T p", "ref value")]
    [InlineData("owned struct", "borrowed", "Gauge p", "value")]
    [InlineData("linear struct", "frozen", "Ticket p", "value")]
    [InlineData("linear struct", "borrowed ref", "ref Ticket p", "ref value")]
    public void DeclarationAndCallUseTheSameLocationConvention(string shape, string tier, string declaration, string argument)
    {
        var type = LendingConventionTests.Type(shape);
        var parameter = LendingConventionTests.Declared(type, tier);
        var value = CloneFragments.Ref(new LocalVariable("value", type));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitArguments([value], [parameter], [type], writer, diagnostics);

        Assert.Equal(declaration, ParameterEmitter.Emit([parameter], diagnostics));
        Assert.Equal(argument, writer.ToString());
    }

    [Fact]
    public void AnIndexerSharesItsIndexLocationWithBothAccessors()
    {
        var node = HandBuiltModel.Node();
        var type = (StructType)LendingConventionTests.Type("linear struct");
        var integer = new HandBuiltModel().Type("Int32");
        var home = HandBuiltModel.Class("Catalog");
        var slot = LendingConventionTests.Declared(type, "borrowed");
        var mark = new Field("Mark", integer, OwnershipKind.Unrestricted, default) { DeclaringType = type };
        var marked = new MemberAccessExpression(node, Ref(new LocalVariable("p", type)), "Mark", integer, member: new FieldResult(mark, type, []));
        var assigned = new AssignmentExpression(node, marked, Ref(new LocalVariable("value", integer)), integer);
        var indexer = new Indexer(integer, [slot], default)
        {
            DeclaringType = home,
            Getter = new PropertyAccessor { ExpressionBody = marked },
            Setter = new PropertyAccessor { ExpressionBody = assigned },
        };
        var access = new IndexExpression(node, Ref(new LocalVariable("catalog", home)), Ref(new LocalVariable("ticket", type)), integer)
        {
            Indexer = indexer,
            ParameterType = type,
        };
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Contains("this[scoped global::MistIndexLocation<Ticket> __e1]", writer.ToString(), StringComparison.Ordinal);
        Assert.Matches(@"(?s)get\s+\{\s+ref var p = ref __e1.Value;\s+return p\.Mark;", writer.ToString());
        Assert.Matches(@"(?s)set\s+\{\s+ref var p = ref __e1.Value;\s+p\.Mark = value;", writer.ToString());
        Assert.Equal("catalog[new global::MistIndexLocation<Ticket>(ref ticket)]", BodyEmitter.Render(access, diagnostics));
    }

    [Fact]
    public void AnAssignmentLendsItsTargetAndMarksTheStoredValueAsOwned()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var node = HandBuiltModel.Node();
        var local = f.Local("slot", type, OwnershipKind.Owned);
        var borrow = new Method("Borrow", f.Void, [Owned("value", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var fresh = new NewExpression(node, type, [], null, [], []);
        var assignment = new AssignmentExpression(node, Ref(local), fresh, type);
        var initial = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var body = HandBuiltModel.Block(Declare(local, initial), Run(f.Call(borrow, assignment)));
        BodyEmitter.ResetTemporaries();
        using var lifetime = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);

        var emitted = Emitted(body);

        Assert.Matches(@"Borrow\(ref MistOwnership.Lent\(ref slot, new Value\(\), ref __e\d+\)\)", emitted);
    }

    [Fact]
    public void ACompoundAssignmentLendsTheUpdatedSlotAndKeepsItsOwnershipFlag()
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var integer = new HandBuiltModel().Type("Int32");
        var local = f.Local("slot", type, OwnershipKind.Owned);
        var borrow = new Method("Borrow", f.Void, [Owned("value", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var plus = new Operator(OperatorKind.Plus, type, [Owned("left", type, OwnershipKind.Borrowed), new Parameter("step", integer)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(local), BinaryOperatorKind.Add,
            HandBuiltModel.Literal(integer, 2L), type, plus, IncrementForm.None);
        var initial = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var body = HandBuiltModel.Block(Declare(local, initial), Run(f.Call(borrow, compound)));

        BodyEmitter.ResetTemporaries();
        using var lifetime = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);
        var emitted = Emitted(body);

        Assert.Matches(@"Borrow\(ref \(\(MistOwnership\.Taken\(slot = Value\.op_Addition\(ref slot, 2\), ref __e\d+\)\) is var _ \? ref slot :", emitted);
    }

    [Fact]
    public void ADirectCompoundAssignmentUpdatesTheSameLocationItsOperatorBorrows()
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var open = new Method("Open", type, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
        var plus = new Operator(OperatorKind.Plus, type, [Owned("left", type, OwnershipKind.Borrowed), new Parameter("step", f.Int32)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), f.Call(open), BinaryOperatorKind.Add,
            HandBuiltModel.Literal(f.Int32, 2L), type, plus, IncrementForm.None);

        var emitted = Emitted(HandBuiltModel.Block(Run(compound)));

        const string location = "global::MistIndexLocation<Value>.Reference(__e1)";
        Assert.Contains($"_ = (new global::MistIndexLocation<Value>(ref Sink.Open()) switch {{ var __e1 => {location} = Value.op_Addition(ref {location}, 2) }});",
            emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACarriedCompoundAssignmentBindsARefReturningStructReceiverOnce(bool propertyTarget)
    {
        var f = new LifetimeFragments();
        var ticket = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var offset = new StructType("Offset", "", null, null, null);
        var home = new StructType("Catalog", "", null, null, null);
        var open = new Method("Open", home, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
        var node = HandBuiltModel.Node();
        var receiver = f.Call(open);
        var target = propertyTarget
            ? new MemberAccessExpression(node, receiver, "Slot", offset, member: new PropertyResult(new Property("Slot", offset, default) { DeclaringType = home }, home, []))
            : new MemberAccessExpression(node, receiver, "Slot", offset, member: new FieldResult(new Field("Slot", offset, default, default) { DeclaringType = home }, home, []));
        var plus = new Operator(OperatorKind.Plus, offset, [new Parameter("left", offset), Owned("step", ticket, OwnershipKind.Borrowed)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = offset,
        };
        var compound = new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add,
            Ref(f.Local("step", ticket, OwnershipKind.Owned)), offset, plus, IncrementForm.None);

        var emitted = Emitted(HandBuiltModel.Block(Run(compound)));

        const string slot = "global::MistIndexLocation<Catalog>.Reference(__e1).Slot";
        Assert.Contains($"_ = (new global::MistIndexLocation<Catalog>(ref Sink.Open()) switch {{ var __e1 => {slot} = Offset.op_Addition({slot}, ref step) }});",
            emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACompoundAssignmentLendsAnEffectfulFieldTargetWithoutRepeatingItsReceiver()
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var integer = new HandBuiltModel().Type("Int32");
        var home = HandBuiltModel.Class("Catalog");
        var getCatalog = new Method("GetCatalog", home, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var field = new Field("Stored", type, OwnershipKind.Owned, default) { DeclaringType = home };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), f.Call(getCatalog), field.Name, type, member: new FieldResult(field, home, []));
        var plus = new Operator(OperatorKind.Plus, type, [Owned("left", type, OwnershipKind.Borrowed), new Parameter("step", integer)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add,
            HandBuiltModel.Literal(integer, 2L), type, plus, IncrementForm.None);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitArguments([compound], [Owned("slot", type, OwnershipKind.Borrowed)], [type], writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains("new global::MistIndexLocation<Value>(ref Sink.GetCatalog().Stored) is var __e1", emitted, StringComparison.Ordinal);
        Assert.Contains("Value.op_Addition(ref global::MistIndexLocation<Value>.Reference(__e1), 2)", emitted, StringComparison.Ordinal);
        Assert.Contains("? ref global::MistIndexLocation<Value>.Reference(__e1)", emitted, StringComparison.Ordinal);
        Assert.Equal(1, emitted.Split("GetCatalog(", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData("class", "Sink.GetCatalog()", "__e1")]
    [InlineData("struct", "new global::MistIndexLocation<Catalog>(ref Sink.GetCatalog())", "global::MistIndexLocation<Catalog>.Reference(__e1)")]
    [InlineData("type parameter", "Sink.GetCatalog()", "__e1")]
    [InlineData("type parameter location", "new global::MistIndexLocation<T>(ref Sink.GetCatalog())", "global::MistIndexLocation<T>.Reference(__e1)")]
    public void ACarriedCompoundAssignmentBindsTheReceiverAndIndexOnce(string shape, string receiver, string boundReceiver)
    {
        var f = new LifetimeFragments();
        var ticket = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var offset = new StructType("Offset", "", null, null, null);
        MemberType home = shape == "struct" ? new StructType("Catalog", "", null, null, null) : HandBuiltModel.Class("Catalog");
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(home));
        var indexer = new Indexer(offset, [Owned("index", ticket, OwnershipKind.Borrowed)], default) { DeclaringType = home };
        var returned = shape.StartsWith("type parameter", StringComparison.Ordinal) ? parameter : (IMistType)home;
        var getCatalog = new Method("GetCatalog", returned, [], new MemberModifiers { IsStatic = true, IsRef = shape is "struct" or "type parameter location" })
        {
            DeclaringType = f.Sink,
        };
        var getIndex = new Method("GetIndex", ticket, [], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = f.Sink };
        var target = new IndexExpression(HandBuiltModel.Node(), f.Call(getCatalog), f.Call(getIndex), offset)
        {
            Indexer = indexer,
            ParameterType = ticket,
        };
        var plus = new Operator(OperatorKind.Plus, offset, [new Parameter("left", offset), Owned("step", ticket, OwnershipKind.Borrowed)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = offset,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add,
            Ref(f.Local("step", ticket, OwnershipKind.Owned)), offset, plus, IncrementForm.None);

        BodyEmitter.ResetTemporaries();
        var emitted = BodyEmitter.Render(compound, new DiagnosticBag());

        var targetSlot = $"{boundReceiver}[__e2]";
        Assert.Equal($"({receiver} switch {{ var __e1 => (new global::MistIndexLocation<Value>(ref Sink.GetIndex()) switch {{ var __e2 => {targetSlot} = Offset.op_Addition({targetSlot}, ref step) }}) }})", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACompoundAssignmentToAValuePropertyLendsItsTemporariesUntilStatementExit(bool borrowsGetter)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var home = HandBuiltModel.Class("Catalog");
        var property = new Property("Value", type, default) { DeclaringType = home };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("catalog", home)), "Value", type,
            member: new PropertyResult(property, home, []));
        var left = Owned("left", type, borrowsGetter ? OwnershipKind.Borrowed : OwnershipKind.Owned);
        var plus = new Operator(OperatorKind.Plus, type, [left, new Parameter("step", f.Int32)],
            new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add,
            HandBuiltModel.Literal(f.Int32, 2L), type, plus, IncrementForm.None);
        var borrow = new Method("Borrow", f.Void, [Owned("value", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Run(f.Call(borrow, compound)));

        BodyEmitter.ResetTemporaries();
        using var lifetime = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);
        var emitted = Emitted(body);

        if(borrowsGetter)
        {
            Assert.Matches(
                @"(?s)Borrow\(ref MistOwnership\.Lent\(ref (__e\d+), \(catalog switch \{ var (__e\d+) => \2\.Value = "
                + @"Value\.op_Addition\(ref MistOwnership\.Lent\(ref (__e\d+), \2\.Value, ref (__e\d+)\), 2\) \}\), ref (__e\d+)\)\)"
                + @".*finally.*if \(\4\).*\3\.Drop\(\).*if \(\5\).*\1\.Drop\(\)",
                emitted);
        }
        else
        {
            Assert.Matches(@"(?s)Borrow\(ref MistOwnership.Lent\(ref (__e\d+), catalog\.Value \+= 2, ref (__e\d+)\)\).*finally.*if \(\2\).*\1.Drop\(\)", emitted);
        }
    }

    [Fact]
    public void AValueGetterIsEvaluatedOnceAndLentUntilStatementExit()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var node = HandBuiltModel.Node();
        var home = HandBuiltModel.Class("Catalog");
        var property = new Property("Value", type, default) { DeclaringType = home };
        var access = new MemberAccessExpression(node, Ref(new LocalVariable("catalog", home)), "Value", type,
            member: new PropertyResult(property, home, []));
        var borrow = new Method("Borrow", f.Void, [Owned("value", type, OwnershipKind.Borrowed)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block(Run(f.Call(borrow, access)));
        BodyEmitter.ResetTemporaries();
        using var lifetime = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);

        var emitted = Emitted(body);

        _ = Assert.Single(System.Text.RegularExpressions.Regex.Matches(emitted, @"catalog\.Value"));
        Assert.Matches(@"(?s)Borrow\(ref MistOwnership.Lent\(ref (__e\d+), catalog\.Value, ref (__e\d+)\)\).*finally.*if \(\2\).*\1.Drop\(\)", emitted);
    }

    [Fact]
    public void AValueMadeInsideTheArgumentIsPassedFromAnAddressableTemporary()
    {
        var type = LendingConventionTests.Type("linear struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var value = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([value], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref MistOwnership.Lent(ref (new Ticket[1])[0], new Ticket())", writer.ToString());
    }

    [Fact]
    public void AnIdentityCastLendsTheLocationItConverts()
    {
        var type = LendingConventionTests.Type("linear struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var cast = new CastExpression(HandBuiltModel.Node(), CloneFragments.Ref(new LocalVariable("left", type)), type, [], type);
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([cast], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref left", writer.ToString());
    }

    [Fact]
    public void AnUnwrappedPayloadIsLentFromAnAddressableTemporary()
    {
        var shapes = new ResultModel();
        var type = LendingConventionTests.Type("linear struct");
        var result = shapes.Result(type, shapes.Text);
        var make = new Method("Make", result, [], new MemberModifiers { IsStatic = true });
        var bump = new Method("Bump", shapes.Integer, [LendingConventionTests.Declared(type, "borrowed")], new MemberModifiers { IsStatic = true });
        var payload = shapes.Propagate(CloneFragments.Call(make, null, 0), result);

        var emitted = Emitted(HandBuiltModel.Block(Run(CloneFragments.Call(bump, null, 0, payload))));

        Assert.Matches(@"Bump\(ref MistOwnership\.Lent\(ref \(new Ticket\[1\]\)\[0\], __e\d+\.\w+\.Item2\)\)", emitted);
    }

    [Fact]
    public void ExchangeLendsTheOldValueFromAnAddressableTemporary()
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("linear struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var slot = CloneFragments.Ref(new LocalVariable("slot", type));
        var replace = new ReplaceExpression(node, slot, new NewExpression(node, type, [], null, [], []), type);
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([replace], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref MistOwnership.Lent(ref (new Ticket[1])[0], MistExchange.Replace<Ticket>(new Ticket(), ref slot))", writer.ToString());
    }

    [Fact]
    public void ACoalesceLendsThePayloadInPlaceOrLendsTheFallback()
    {
        var built = new HandBuiltModel();
        var type = LendingConventionTests.Type("linear struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var optional = CloneFragments.Ref(new LocalVariable("optional", new UnionType([type, built.Type("Void")])));
        var fallback = CloneFragments.Ref(new LocalVariable("fallback", type));
        var selection = new CoalesceExpression(HandBuiltModel.Node(), optional, fallback, type);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitArguments([selection], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref (MistOwnership.PresentPayload(ref optional) is { IsEmpty: false } __e1 ? ref __e1[0] : ref fallback)", writer.ToString());
    }

    [Fact]
    public void AUnaryBorrowingOperatorDeclaresAndCallsANamedMethodByLocation()
    {
        var type = (StructType)LendingConventionTests.Type("linear struct");
        var integer = new HandBuiltModel().Type("Int32");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var op = new Operator(OperatorKind.Minus, integer, [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };

        var operand = CloneFragments.Ref(new LocalVariable("value", type));
        var unary = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, operand, integer) { Operator = op, ParameterTypes = [type] };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        OperatorEmitter.Emit(op, writer, diagnostics);

        Assert.StartsWith("public static int op_Subtraction(scoped ref Ticket p)", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal("Ticket.op_Subtraction(ref value)", BodyEmitter.Render(unary, diagnostics));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionDeclaresAndCallsANamedMethodByLocation(bool implicitCast)
    {
        var type = (StructType)LendingConventionTests.Type("linear struct");
        var integer = new HandBuiltModel().Type("Int32");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var conversion = new CastOperator(integer, parameter, implicitCast, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
        };
        type.CastOperatorsList.Add(conversion);

        var node = HandBuiltModel.Node();
        var operand = CloneFragments.Ref(new LocalVariable("value", type));
        var candidates = new[] { new ConversionFunction(conversion, type, integer) };
        Expression cast = implicitCast
            ? new ImplicitConversionExpression(node, operand, integer, candidates)
            : new CastExpression(node, operand, integer, candidates, integer);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        CastOperatorEmitter.Emit(conversion, writer, diagnostics);

        Assert.StartsWith("public static int __mistBorrowCast0(scoped ref Ticket p)", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal("Ticket.__mistBorrowCast0(ref value)", BodyEmitter.Render(cast, diagnostics));
    }

    [Fact]
    public void ASwitchBorrowsOnlyTheSelectedArmLocation()
    {
        var node = HandBuiltModel.Node();
        var type = LendingConventionTests.Type("linear struct");
        var boolean = new HandBuiltModel().Type("Boolean");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var subject = CloneFragments.Ref(new LocalVariable("takeLeft", boolean));
        var left = CloneFragments.Ref(new LocalVariable("left", type));
        var right = CloneFragments.Ref(new LocalVariable("right", type));
        var selection = new SwitchExpression(node, subject,
        [
            new SwitchArm(node, new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)), null, left),
            new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, right),
        ], type);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitArguments([selection], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal(
            "ref (takeLeft is var __e1 && __e1 is true ? ref left : ref (__e1 is var _ ? ref right : ref MistOwnership.NoMatchingLocation<Ticket>()))",
            writer.ToString());
    }

    [Fact]
    public void ASequencedSwitchArmAssignsTheReferenceAfterRunningItsOwnStatements()
    {
        var built = new HandBuiltModel();
        var boolean = built.Type("Boolean");
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = built.Model.AddStandardAssembly() };
        var type = LendingConventionTests.Type("linear struct");
        var home = HandBuiltModel.Class("Probe");
        var effects = new Method("RunEffect", unit, [], new MemberModifiers { IsStatic = true }) { DeclaringType = home };
        var get = new Method("Get", type, [new Parameter("unit", unit)], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = home };
        var node = HandBuiltModel.Node();
        var run = new InvocationExpression(node, new MethodReferenceExpression(node, effects), [], unit, effects, []);
        var location = new InvocationExpression(node, new MethodReferenceExpression(node, get), [run], type, get, [unit]);
        var selection = new SwitchExpression(node, CloneFragments.Ref(new LocalVariable("takeLeft", boolean)),
        [
            new SwitchArm(node, new ComparisonPattern(node, boolean, ComparisonKind.Equal, HandBuiltModel.Literal(boolean, true)), null, location),
            new SwitchArm(node, new CatchAllPattern(node, boolean, null), null, CloneFragments.Ref(new LocalVariable("right", type))),
        ], type);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequencedLocation(selection, "scoped ref Ticket answer = ref ", writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains("scoped ref Ticket __e1 = ref System.Runtime.CompilerServices.Unsafe.NullRef<Ticket>();", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)case true:.*RunEffect\(\);\s+__e1 = ref .*Get\(Standard.Void.Instance\);", emitted);
        Assert.Contains("__e1 = ref right;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ACoalesceRunsTheFallbackStatementsOnlyOnTheAbsentPath()
    {
        var node = HandBuiltModel.Node();
        var built = new HandBuiltModel();
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = built.Model.AddStandardAssembly() };
        var type = LendingConventionTests.Type("linear struct");
        var home = HandBuiltModel.Class("Probe");
        var effects = new Method("RunEffect", unit, [], new MemberModifiers { IsStatic = true }) { DeclaringType = home };
        var get = new Method("Get", type, [new Parameter("unit", unit)], new MemberModifiers { IsStatic = true, IsRef = true }) { DeclaringType = home };
        var effect = new InvocationExpression(node, new MethodReferenceExpression(node, effects), [], unit, effects, []);
        var fallback = new InvocationExpression(node, new MethodReferenceExpression(node, get), [effect], type, get, [unit]);
        var optional = CloneFragments.Ref(new LocalVariable("optional", new UnionType([type, unit])));
        var coalesce = new CoalesceExpression(node, optional, fallback, type);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequencedLocation(coalesce, "scoped ref Ticket answer = ref ", writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.Contains("if (MistOwnership.PresentPayload(ref optional) is { IsEmpty: false } __e2)", emitted, StringComparison.Ordinal);
        Assert.Contains("__e1 = ref __e2[0];", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)else\s+\{\s+(?:\w+\.)?RunEffect\(\);\s+__e1 = ref .*Get\(Standard.Void.Instance\);", emitted);
        Assert.Contains("scoped ref Ticket answer = ref __e1;", emitted, StringComparison.Ordinal);
    }
}