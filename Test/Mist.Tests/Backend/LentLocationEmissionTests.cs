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
    [InlineData("owned struct", "borrowed", "scoped ref Gauge p", "ref value")]
    [InlineData("owned type parameter", "borrowed", "scoped ref T p", "ref value")]
    [InlineData("readonly owned struct", "borrowed", "Point p", "value")]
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

    [Theory]
    [InlineData("readonly owned struct", "ref (new Point[] { value })[0]")]
    [InlineData("owned class", "ref (new Engine[] { value })[0]")]
    [InlineData("int", "ref (new int[] { value })[0]")]
    [InlineData("owned type parameter", "ref value")]
    [InlineData("owned struct", "ref value")]
    public void AnOpenBorrowHasOneReferenceSignatureForEveryClosing(string shape, string expected)
    {
        var type = shape == "int" ? new HandBuiltModel().Type("Int32") : LendingConventionTests.Type(shape);
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var method = new Method("Peek", new HandBuiltModel().Type("Int32"), [parameter], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = HandBuiltModel.Class("Box"),
            TypeParametersList = { open },
        };
        var value = CloneFragments.Ref(new LocalVariable("value", type));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitArguments([value], [parameter], [type], writer, diagnostics, method);

        Assert.Equal(expected, writer.ToString());
        var declaration = new CSharpWriter();
        MethodEmitter.Emit(method, false, declaration, diagnostics);
        Assert.Contains("Peek<T>(scoped ref T p)", declaration.ToString());
        Assert.DoesNotContain("Peek<T>(T p)", declaration.ToString());
    }

    [Fact]
    public void AnAbstractBorrowTakesAReferenceToTheReadonlyStructsValue()
    {
        var f = new LifetimeFragments();
        var contract = new AbstractType("IReader", "Probe", new Scope(null), null, null);
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var slot = new Method("Peek", f.Int32, [parameter], default)
        {
            DeclaringType = contract,
            TypeParametersList = { open },
        };
        var point = LendingConventionTests.Type("readonly owned struct");
        var argument = Ref(new LocalVariable("point", point));
        var caller = new Method("Call", f.Int32, [], default)
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Run(f.Call(slot, argument))),
        };
        f.AddSourceTypes(contract, f.Sink);
        contract.MethodsList.Add(slot);
        f.Sink.MethodsList.Add(caller);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var declaration = new CSharpWriter();
        var arguments = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitInterfaceMethod(slot, declaration, diagnostics);
        BodyEmitter.EmitArguments([argument], [parameter], [point], arguments, diagnostics, slot);

        Assert.Contains("Peek<T>(scoped ref T p)", declaration.ToString());
        Assert.Equal("ref (new Point[] { point })[0]", arguments.ToString());
    }

    [Theory]
    [InlineData("owned struct", "")]
    [InlineData("readonly owned struct", "int global::Probe.IReader<Point>.Peek(scoped ref Point p) => this.Peek(p);")]
    public void AClosedAnswerBridgesOnlyADifferentDeclaredConvention(string shape, string expected)
    {
        var f = new LifetimeFragments();
        var contract = new AbstractType("IReader<>", "Probe", new Scope(null), null, null);
        var open = new TypeParameter("T", 0, contract.Scope, contract)
        {
            ConstraintsList = { new KeywordConstraint(TypeParameterConstraintKind.Owned) },
        };
        contract.TypeParametersList.Add(open);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var slot = new Method("Peek", f.Int32, [LendingConventionTests.Declared(open, "borrowed")], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var type = LendingConventionTests.Type(shape);
        var answer = new Method("Peek", f.Int32, [LendingConventionTests.Declared(type, "borrowed")], modifiers) { DeclaringType = f.Sink };
        f.Sink.MethodsList.Add(answer);
        f.Sink.BaseAbstractTypes.Add(new ConstructedType(contract, [type]));
        f.AddSourceTypes(contract, f.Sink);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var writer = new CSharpWriter();
        var emitted = false;

        ConstraintSlotBridgeEmitter.Emit(f.Sink, writer, new DiagnosticBag(), ref emitted);

        Assert.Equal(expected, writer.ToString().Trim());
    }

    [Theory]
    [InlineData(false, "ref gauge, default(global::System.ValueTuple), ref (new Point[] { point })[0]")]
    [InlineData(true, "ref (new Point[] { point })[0], (8, 9), ref gauge")]
    public void FixedBorrowsOnEitherSideOfAPackUseTheirDeclaredSlots(bool populated, string expected)
    {
        var f = new LifetimeFragments();
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var last = new Parameter("q", LendingConventionTests.Type("owned type parameter"), first.Modifier);
        var pack = new Parameter("items", new TupleType(populated ? [f.Int32, f.Int32] : [])) { IsFlattened = true };
        var method = new Method("Peek", f.Int32, [first, pack, last], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var point = Ref(f.Local("point", LendingConventionTests.Type("readonly owned struct")));
        var gauge = Ref(f.Local("gauge", LendingConventionTests.Type("owned struct")));
        Expression[] arguments = populated ? [point, HandBuiltModel.Literal(f.Int32, 8L), HandBuiltModel.Literal(f.Int32, 9L), gauge] : [gauge, point];
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments(arguments, method.ParametersList, [arguments[0].Type, pack.Type, arguments[^1].Type], writer, new DiagnosticBag(), method);

        Assert.Equal(expected, writer.ToString());
    }

    [Fact]
    public void EachGenericBorrowUsesItsDeclaredType()
    {
        var open = LendingConventionTests.Type("owned type parameter");
        var first = LendingConventionTests.Declared(open, "borrowed");
        var second = new Parameter("q", LendingConventionTests.Type("owned type parameter"), first.Modifier);
        var method = new Method("Peek", new HandBuiltModel().Type("Int32"), [first, second], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = HandBuiltModel.Class("Box"),
        };
        var point = LendingConventionTests.Type("readonly owned struct");
        var gauge = LendingConventionTests.Type("owned struct");
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var p = Ref(new LocalVariable("point", point));
        var q = Ref(new LocalVariable("gauge", gauge));

        BodyEmitter.EmitArguments([p, q], [first, second], [point, gauge], writer, diagnostics, method);

        Assert.Equal("ref (new Point[] { point })[0], ref gauge", writer.ToString());
        Assert.Equal("scoped ref T p, scoped ref T q", ParameterEmitter.Emit([first, second], diagnostics, method: method));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGenericBorrowReadsAPrimitiveFieldOnce(bool readOnly)
    {
        var f = new LifetimeFragments();
        var field = new Field("Number", f.Int32, default, new MemberModifiers { IsStatic = true, IsReadonly = readOnly }) { DeclaringType = f.Sink };
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([new FieldReferenceExpression(HandBuiltModel.Node(), field)], [parameter], [f.Int32], writer, new DiagnosticBag());

        Assert.Equal("ref (new int[] { Sink.Number })[0]", writer.ToString());
    }

    [Theory]
    [InlineData("readonly field", "ref (new Gauge[] { Sink.Source })[0]")]
    [InlineData("field", "ref Sink.Source")]
    [InlineData("iteration variable", "ref (new Gauge[] { item })[0]")]
    [InlineData("readonly parameter", "ref (new Gauge[] { p })[0]")]
    [InlineData("element", "ref items[Sink.Risky()]")]
    public void AMutableBorrowUsesTheOriginalStorageWhenWritable(string shape, string expected)
    {
        var f = new LifetimeFragments();
        var type = LendingConventionTests.Type("owned struct");
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        Expression argument = shape switch
        {
            "field" or "readonly field" => Ref(new Field("Source", type, default,
                new MemberModifiers { IsStatic = true, IsReadonly = shape == "readonly field" })
            { DeclaringType = f.Sink }),
            "iteration variable" => Ref(new LocalVariable("item", type) { IsReadonly = true }),
            "readonly parameter" => Ref(LendingConventionTests.Declared(type, "readonly ref")),
            "element" => new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("items", SizedSequenceTypes.ArrayOf(type, null))), f.Call(f.Risky), type),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([argument], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal(expected, writer.ToString());
    }

    [Fact]
    public void ATemporaryBorrowBeforeAnAwaitUsesAnArrayElementInArgumentOrder()
    {
        var f = new LifetimeFragments();
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var second = new Parameter("second", f.Int32);
        var pending = Drop(f.Local("pending", f.Task));
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([f.Call(f.Risky), pending], [first, second], [f.Int32, f.Int32], writer, new DiagnosticBag());

        Assert.Equal("ref (new int[] { Sink.Risky() })[0], await pending", writer.ToString());
    }

    [Theory]
    [InlineData("readonly field", "int __e1 = Sink.Number;\nawait pending;\n", "ref __e1")]
    [InlineData("field", "int __e1 = Sink.Number;\nawait pending;\n", "ref __e1")]
    [InlineData("alias", "int __e1 = alias;\nawait pending;\n", "ref __e1")]
    public void AHoistedAwaitPreservesTheBorrowedValueBeforeSuspension(string shape, string statements, string borrow)
    {
        var f = new LifetimeFragments();
        var field = new Field("Number", f.Int32, default, new MemberModifiers { IsStatic = true, IsReadonly = shape == "readonly field" }) { DeclaringType = f.Sink };
        Expression argument = shape == "alias" ? Ref(new LocalVariable("alias", f.Int32) { IsRef = true }) : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        Parameter[] parameters = [first, new Parameter("second", unit)];
        Expression[] arguments = [argument, Drop(f.Local("pending", f.ValueTaskOf(unit)))];
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        using var plan = BodyEmitter.EmitHoisted(UnitHoisting.Plan(arguments, parameters), writer, diagnostics);
        BodyEmitter.EmitArguments(arguments, parameters, [f.Int32, unit], writer, diagnostics);

        Assert.Equal($"{statements}{borrow}, global::Standard.Void.Instance", writer.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AGenericBorrowUsesTheNarrowedOptionalsStorage()
    {
        var type = LendingConventionTests.Type("owned struct");
        var optional = new UnionType([type, new StructType("Void", "Standard", new Scope(null), null, null)]);
        var value = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", optional), type);
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([value], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref global::MistOwnership.NarrowedPayload(in value)", writer.ToString());
    }

    [Fact]
    public void AConvertedBorrowUsesATemporaryOfTheParameterType()
    {
        var model = new HandBuiltModel();
        var value = Ref(new LocalVariable("value", model.Type("Int32")));
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([value], [parameter], [model.Type("Int64")], writer, new DiagnosticBag());

        Assert.Equal("ref (new long[] { value })[0]", writer.ToString());
    }

    [Fact]
    public void AnAsyncGenericBorrowKeepsAValueSignatureAndArgument()
    {
        var open = LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var method = new Method("Later", open, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var type = LendingConventionTests.Type("owned struct");

        BodyEmitter.EmitArguments([Ref(new LocalVariable("value", type))], [parameter], [type], writer, diagnostics, method);

        Assert.Equal("T p", ParameterEmitter.Emit([parameter], diagnostics, method: method));
        Assert.Equal("value", writer.ToString());
    }

    [Fact]
    public void AFunctionValuePassesItsOwnValueParameterToTheBorrowerByReference()
    {
        var type = LendingConventionTests.Type("owned struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var result = new HandBuiltModel().Type("Int32");
        var method = new Method("Tune", result, [parameter], new MemberModifiers { IsStatic = true });
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, method, new FunctionType([type], result));

        Assert.Contains("Tune(ref __arg0)", BodyEmitter.Render(group, new DiagnosticBag()), StringComparison.Ordinal);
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

        Assert.Matches(@"Borrow\(ref global::MistOwnership.Lent\(ref slot, new Value\(\), ref __e\d+\)\)", emitted);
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

        Assert.Matches(@"Borrow\(ref \(\(global::MistOwnership\.Taken\(slot = Value\.op_Addition\(ref slot, 2\), ref __e\d+\)\) is var _ \? ref slot :", emitted);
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
        var indexer = new Indexer(offset, [new Parameter("index", offset)], default) { DeclaringType = home };
        var returned = shape.StartsWith("type parameter", StringComparison.Ordinal) ? parameter : (IMistType)home;
        var getCatalog = new Method("GetCatalog", returned, [], new MemberModifiers { IsStatic = true, IsRef = shape is "struct" or "type parameter location" })
        {
            DeclaringType = f.Sink,
        };
        var getIndex = new Method("GetIndex", offset, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var target = new IndexExpression(HandBuiltModel.Node(), f.Call(getCatalog), f.Call(getIndex), offset)
        {
            Indexer = indexer,
            ParameterType = offset,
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
        var update = $"{targetSlot} = Offset.op_Addition({targetSlot}, ref step)";
        Assert.Equal(
            receiver.StartsWith("new ", StringComparison.Ordinal)
                ? $"({receiver} switch {{ var __e1 => (Sink.GetIndex() switch {{ var __e2 => {update} }}) }})"
                : $"(({receiver}, Sink.GetIndex()) switch {{ (var __e1, var __e2) => {update} }})",
            emitted);
    }

    [Fact]
    public void AValueMadeInsideTheArgumentIsPassedFromAnAddressableTemporary()
    {
        var type = LendingConventionTests.Type("linear struct");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var value = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([value], [parameter], [type], writer, new DiagnosticBag());

        Assert.Equal("ref (new Ticket[] { new Ticket() })[0]", writer.ToString());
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

        Assert.Matches(@"Bump\(ref \(new Ticket\[\] \{ __e\d+\.\w+\.Item2 \}\)\[0\]\)", emitted);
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

        Assert.Equal("ref (new Ticket[] { global::MistExchange.Replace<Ticket>(new Ticket(), ref slot) })[0]", writer.ToString());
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

        Assert.Equal("ref (global::MistOwnership.PresentPayload(ref optional) is { IsEmpty: false } __e1 ? ref __e1[0] : ref fallback)", writer.ToString());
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
            "ref (takeLeft is var __e1 && __e1 is true ? ref left : ref (__e1 is var _ ? ref right : ref global::MistOwnership.NoMatchingLocation<Ticket>()))",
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
        Assert.Contains("scoped ref Ticket __e1 = ref global::System.Runtime.CompilerServices.Unsafe.NullRef<Ticket>();", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)case true:.*RunEffect\(\);\s+__e1 = ref .*Get\(global::Standard.Void.Instance\);", emitted);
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
        Assert.Contains("if (global::MistOwnership.PresentPayload(ref optional) is { IsEmpty: false } __e2)", emitted, StringComparison.Ordinal);
        Assert.Contains("__e1 = ref __e2[0];", emitted, StringComparison.Ordinal);
        Assert.Matches(@"(?s)else\s+\{\s+(?:\w+\.)?RunEffect\(\);\s+__e1 = ref .*Get\(global::Standard.Void.Instance\);", emitted);
        Assert.Contains("scoped ref Ticket answer = ref __e1;", emitted, StringComparison.Ordinal);
    }
}