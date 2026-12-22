using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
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

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class LaterSlotCallEmissionTests
{
    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData("Int16", -1, false, "-1")]
    [InlineData("SByte", -1, false, "-1")]
    [InlineData("Byte", 7, false, "7")]
    [InlineData("Byte", 7, true, "-(-7)")]
    public void NarrowingConstantsKeepTheParameterTargetInBothPositions(string targetName, int value, bool nested, string spelling)
    {
        var target = slots.Refinements.Built.Type(targetName);
        Expression constant = HandBuiltModel.Literal(slots.Int, Math.Abs(value));
        if(value < 0 || nested)
        {
            constant = Negate(constant);
        }

        if(nested)
        {
            constant = Negate(constant);
        }

        var (call, slot) = LaterCall(constant, target, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        Assert.Equal($"(((int[])(new int[m])) switch {{ var __e1 => Use(__e1.Length, {spelling}, __e1) }})", Render(call));
        Assert.Equal($"int[] __e1 = (new int[m]);\nUse(__e1.Length, {spelling}, __e1);", Statement(new ExpressionStatement(call)));
    }

    [Fact]
    public void LambdaAndNullArgumentsKeepTheirTargetInTheCall()
    {
        var model = slots.Refinements.Built;
        var callback = new FunctionType([], slots.Int);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], HandBuiltModel.Literal(slots.Int, 2L), null, false, callback);
        var optional = model.Interner.GetOrCreateUnionType([model.Type("String"), model.Type("Void")]);
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var (lambdaCall, lambdaSlot) = LaterCall(lambda, callback, slots.Int);
        var (nullCall, nullSlot) = LaterCall(absent, optional, slots.Int);
        using var routes = SlotRoutes.Enter([lambdaSlot, nullSlot]);

        Assert.Contains("Use(__e1.Length, () => 2, __e1)", Render(lambdaCall), StringComparison.Ordinal);
        Assert.Contains("Use(__e1.Length, () => 2, __e1);", Statement(new ExpressionStatement(lambdaCall)), StringComparison.Ordinal);
        Assert.Contains("Use(__e1.Length, null, __e1)", Render(nullCall), StringComparison.Ordinal);
        Assert.Contains("Use(__e1.Length, null, __e1);", Statement(new ExpressionStatement(nullCall)), StringComparison.Ordinal);
    }

    [Fact]
    public void OptionalDefaultKeepsItsTypeBeforeTheCarrier()
    {
        var model = slots.Refinements.Built;
        var optional = model.Interner.GetOrCreateUnionType([model.Type("String"), model.Type("Void")]);
        var (call, slot) = LaterCall(new DefaultExpression(HandBuiltModel.Node(), optional), optional, slots.Int,
            wrapCarrier: carrier => StaticCall("Carry", carrier.Type, carrier));
        using var routes = SlotRoutes.Enter([slot]);

        Assert.StartsWith("string? __e1 = null;\nint[] __e2 = Carry(new int[m]);\n", Statement(CallStatement(call, valued: false)), StringComparison.Ordinal);
        Assert.StartsWith("int result = (((string?)(null)) switch { var __e1 => (((int[])(Carry(new int[m]))) switch", Statement(CallStatement(call, valued: true)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("absence", "string?", "null")]
    [InlineData("tuple", "(int, (string?, int))", "(First(), (null, Second()))")]
    [InlineData("lambda", "System.Func<int>", "() => 2")]
    public void SwitchRetainsItsBoundTypeAndRunsBeforeTheCarrier(string shape, string target, string arm)
    {
        var model = slots.Refinements.Built;
        var optional = model.Interner.GetOrCreateUnionType([model.Type("String"), model.Type("Void")]);
        var node = HandBuiltModel.Node();
        Expression value = shape switch
        {
            "absence" => new VoidLiteralExpression(node, VoidReading.Absence, optional),
            "tuple" => ContextualTuple(StaticCall("First", slots.Int), StaticCall("Second", slots.Int)),
            _ => new LambdaExpression(node, [], HandBuiltModel.Literal(slots.Int, 2L), null, false, new FunctionType([], slots.Int)),
        };
        var selection = new SwitchExpression(node, StaticCall("Select", slots.Int),
            [new SwitchArm(node, new CatchAllPattern(node, slots.Int, null), null, value)], value.Type);
        var (call, slot) = LaterCall(selection, value.Type, slots.Int,
            wrapCarrier: carrier => StaticCall("Carry", carrier.Type, carrier));
        using var routes = SlotRoutes.Enter([slot]);

        var expression = $"Select() switch {{ var _ => {arm} }}";
        Assert.StartsWith($"{target} __e1 = {expression};\nint[] __e2 = Carry(new int[m]);\n", Statement(CallStatement(call, valued: false)), StringComparison.Ordinal);
        Assert.StartsWith($"int result = ((({target})({expression})) switch {{ var __e1 => (((int[])(Carry(new int[m]))) switch",
            Statement(CallStatement(call, valued: true)), StringComparison.Ordinal);
    }

    [Fact]
    public void BoundUnionKeepsTheRepresentationUsedByTheParameterConversion()
    {
        var model = slots.Refinements.Built;
        var union = model.Interner.GetOrCreateUnionType([slots.Int, model.Type("String")]);
        var (call, slot) = LaterCall(StaticCall("ReadUnion", union), UnknownType.Instance, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        var declaration = $"{TypeNameEmitter.Emit(union)} __e1 = ReadUnion();";
        var bound = $"(({TypeNameEmitter.Emit(union)})(ReadUnion()))";
        const string invoke = "Use(__e2.Length, (__e1).Payload, __e2)";
        var statement = Statement(CallStatement(call, valued: false));
        var expression = Statement(CallStatement(call, valued: true));
        Assert.StartsWith(declaration, statement, StringComparison.Ordinal);
        Assert.StartsWith($"int result = ({bound} switch", expression, StringComparison.Ordinal);
        Assert.Contains(invoke, statement, StringComparison.Ordinal);
        Assert.Contains(invoke, expression, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedTupleKeepsItsTargetAndEvaluatesElementsBeforeTheCarrier(bool valued)
    {
        var tuple = ContextualTuple(StaticCall("First", slots.Int), StaticCall("Second", slots.Int));
        var (call, slot) = LaterCall(tuple, tuple.Type, slots.Int, wrapCarrier: carrier => StaticCall("Carry", carrier.Type, carrier));
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued));
        Assert.Equal(valued
            ? "int result = (((int)(First())) switch { var __e1 => (((int)(Second())) switch { var __e2 => (((int[])(Carry(new int[m]))) switch"
                + " { var __e3 => Use(__e3.Length, (__e1, (null, __e2)), __e3) }) }) });"
            : "int __e1 = First();\nint __e2 = Second();\nint[] __e3 = Carry(new int[m]);\nUse(__e3.Length, (__e1, (null, __e2)), __e3);",
            text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedTupleKeepsItsTargetAcrossAUnitHoistInTheCarrier(bool valued)
    {
        var tuple = ContextualTuple(StaticCall("First", slots.Int), StaticCall("Second", slots.Int));
        var nothing = slots.Refinements.Built.Type("Void");
        var (call, slot) = LaterCall(tuple, tuple.Type, slots.Int,
            wrapCarrier: carrier => StaticCall("Carry", carrier.Type, carrier, StaticCall("Mark", nothing)));
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued));
        Assert.StartsWith("(int, (string?, int)) __e1 = (First(), (null, Second()));\nint[] __e2 = new int[m];\nMark();\n",
            text, StringComparison.Ordinal);
        Assert.Matches(@"Use\(\w+\.Length, __e1, \w+\)", text);
    }

    [Fact]
    public void TupleElementReadsTheLocalBeforeAUnitCallInTheNextElement()
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var prior = HandBuiltRefinements.Local(slots.Int, "prior");
        var tuple = ContextualTuple(prior, StaticCall("Second", slots.Int, StaticCall("Change", nothing)));
        var (call, slot) = LaterCall(tuple, tuple.Type, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued: true));
        Assert.Equal("int __e1 = prior;\nChange();\nint result = (((int)(Second(Standard.Void.Instance))) switch"
            + " { var __e2 => (((int[])(new int[m])) switch { var __e3 => Use(__e3.Length, (__e1, (null, __e2)), __e3) }) });", text);
    }

    [Fact]
    public void MethodGroupReceiversAreReadBeforeTheCarrierInBothPositions()
    {
        var array = slots.ArrayOf(UnknownType.Instance);
        var groupType = new FunctionType([array], slots.Int);
        var owner = HandBuiltModel.Class("Reader");
        var method = new Method("Read", slots.Int, [new Parameter("items", array)], default) { DeclaringType = owner };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner, "reader"), method, groupType);
        var (call, slot) = LaterCall(group, groupType, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        Assert.Equal("(((System.Func<int[], int>)(reader.Read)) switch { var __e1 => (((int[])(new int[m])) switch { var __e2 => Use(__e2.Length, __e1, __e2) }) })",
            Render(call));
        Assert.Equal("System.Func<int[], int> __e1 = reader.Read;\nint[] __e2 = (new int[m]);\nUse(__e2.Length, __e1, __e2);",
            Statement(new ExpressionStatement(call)));
    }

    [Fact]
    public void GenericUnitResultAdaptsTheBoundMethodGroup()
    {
        var array = slots.ArrayOf(UnknownType.Instance);
        var nothing = slots.Refinements.Built.Type("Void");
        var groupType = new FunctionType([array], nothing);
        var owner = HandBuiltModel.Class("Reader");
        var method = new Method("Load", nothing, [new Parameter("items", array)], default) { DeclaringType = owner };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), StaticCall("Pick", owner), method, groupType);
        var result = new TypeParameter("R", 1, new Scope(null), null);
        var (call, slot) = LaterCall(group, groupType, slots.Int, firstDeclaration: new FunctionType([array], result));
        var use = call.Method!;
        result.DeclaringMethod = use;
        use.TypeParametersList.Add(result);
        var receiver = (MethodReferenceExpression)call.Receiver;
        var target = new MethodReferenceExpression(call.Node, use, [.. receiver.TypeArguments, nothing]);
        call = new InvocationExpression(call.Node, target, call.Arguments, call.Type, use, call.ParameterTypes);
        using var routes = SlotRoutes.Enter([slot]);

        var statement = Statement(CallStatement(call, valued: false));
        var expression = Statement(CallStatement(call, valued: true));
        const string adapted = "(__arg0) => { __e1(__arg0); return Standard.Void.Instance; }";
        Assert.StartsWith("System.Action<int[]> __e1 = Pick().Load;", statement, StringComparison.Ordinal);
        Assert.StartsWith("int result = (((System.Action<int[]>)(Pick().Load)) switch", expression, StringComparison.Ordinal);
        Assert.Contains(adapted, statement, StringComparison.Ordinal);
        Assert.Contains(adapted, expression, StringComparison.Ordinal);
        Assert.Equal(2, statement.Split("Pick()", StringSplitOptions.None).Length);
        Assert.Equal(2, expression.Split("Pick()", StringSplitOptions.None).Length);
    }

    [Fact]
    public void VoidCallsBindTheCarrierBeforeReturnsLambdasAndHoistedUse()
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var (call, slot) = LaterCall(HandBuiltModel.Literal(slots.Int, 1L), slots.Int, nothing);
        using var routes = SlotRoutes.Enter([slot]);

        const string calls = "int[] __e1 = (new int[m]);\nUse(__e1.Length, 1, __e1);";
        Assert.Equal(calls + "\nreturn;", Statement(new ReturnStatement(call, nothing)));
        Assert.Contains(calls, Render(new LambdaExpression(HandBuiltModel.Node(), [], call, null, false, new FunctionType([], nothing))), StringComparison.Ordinal);
        Assert.Equal(calls + "\nVoid unit = Standard.Void.Instance;", Statement(new LocalDeclarationStatement(new LocalVariable("unit", nothing), call)));
    }

    [Fact]
    public void ForInitializerAndIteratorEmitBoundCallsAsStatements()
    {
        var (start, startSlot) = LaterCall(HandBuiltModel.Literal(slots.Int, 1L), slots.Int, slots.Int);
        var (step, stepSlot) = LaterCall(HandBuiltModel.Literal(slots.Int, 2L), slots.Int, slots.Int);
        var loop = new ForStatement(new ExpressionStatement(start), null, step, HandBuiltModel.Block());
        using var routes = SlotRoutes.Enter([startSlot, stepSlot]);

        var text = Statement(loop);
        Assert.Contains("int[] __e1 = (new int[m]);\nUse(__e1.Length, 1, __e1);\nwhile (true)", text, StringComparison.Ordinal);
        Assert.Contains("int[] __e2 = (new int[m]);\nUse(__e2.Length, 2, __e2);", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarlierValueIsReadBeforeALaterUnitCallWithAPlainCarrier(bool valued)
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var prior = HandBuiltRefinements.Local(slots.Int, "prior");
        var (call, slot) = LaterCall(prior, slots.Int, slots.Int,
            wrapCarrier: carrier => HandBuiltRefinements.Local(carrier.Type, "array"), trailing: StaticCall("Change", nothing));
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued));

        Assert.Equal("int __e1 = prior;\nint[] __e2 = array;\nChange();\n"
            + (valued ? "int result = " : "") + "Use(__e2.Length, __e1, __e2, Standard.Void.Instance);", text);
    }

    [Fact]
    public void ADependentDefaultReadsItsCaptureBeforeALaterUnitCall()
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var seed = HandBuiltSlots.Generic(HandBuiltModel.Class("Seed<>"), "Number", slots.Int);
        var capture = ValueRouteProbes.Capture(slots, ValueRouteProbes.Count(slots));
        var closing = slots.Closed(seed, capture.Value);
        var defaulted = new DefaultExpression(HandBuiltModel.Node(), closing) { Captures = [capture] };
        var (call, slot) = LaterCall(defaulted, closing, slots.Int,
            wrapCarrier: carrier => HandBuiltRefinements.Local(carrier.Type, "array"), trailing: StaticCall("Mark", nothing));
        using var routes = SlotRoutes.Enter([slot, seed.TypeParametersList[0]]);

        Assert.Equal("Probe.Seed __e1 = Probe.Seed.__CreateDefault(p.Count);\nint[] __e2 = array;\nMark();\n"
            + "int result = Use(__e2.Length, __e1, __e2, Standard.Void.Instance);", Statement(CallStatement(call, valued: true)));
    }

    [Fact]
    public void EarlierSpanValueIsBoundInItsOwnSwitch()
    {
        var definition = new StructType("Span<>", "System", new Scope(null), null, null!);
        definition.TypeParametersList.Add(new TypeParameter("T", 0, new Scope(null), null));
        var span = slots.Closed(definition, slots.Int);
        var (call, slot) = LaterCall(HandBuiltRefinements.Local(span, "buffer"), span, slots.Int);
        using var routes = SlotRoutes.Enter([slot]);

        Assert.Equal("(((System.Span<int>)(buffer)) switch { var __e1 => (((int[])(new int[m])) switch { var __e2 => Use(__e2.Length, __e1, __e2) }) })", Render(call));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarlierValueIsReadBeforeAUnitCallInsideTheCarrier(bool valued)
    {
        var nothing = slots.Refinements.Built.Type("Void");
        var prior = HandBuiltRefinements.Local(slots.Int, "prior");
        var (call, slot) = LaterCall(prior, slots.Int, slots.Int, wrapCarrier: carrier =>
            StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", nothing)));
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued));

        Assert.StartsWith("int __e1 = prior;\n", text, StringComparison.Ordinal);
        Assert.Contains("Change();", text, StringComparison.Ordinal);
        Assert.Matches(@"Use\(\w+\.Length, __e1, \w+\)", text);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EarlierRefReturningArgumentKeepsItsLocationBeforeTheCarrier(bool valued, bool hoisted)
    {
        var method = new Method("GetRef", slots.Int, [], new MemberModifiers { IsStatic = true, IsRef = true });
        var location = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method, []), [], slots.Int, method, []);
        var modifier = new ParameterModifier(false, true, default, ByRefDirection.Ref);
        var nothing = slots.Refinements.Built.Type("Void");
        var (call, slot) = LaterCall(location, slots.Int, slots.Int, modifier, carrier => hoisted
            ? StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", nothing))
            : StaticCall("Carry", carrier.Type, carrier));
        using var routes = SlotRoutes.Enter([slot]);

        var text = Statement(CallStatement(call, valued));

        Assert.True(text.IndexOf("GetRef()", StringComparison.Ordinal) < text.IndexOf("Carry(", StringComparison.Ordinal), text);
        Assert.Equal(2, text.Split("GetRef()", StringSplitOptions.None).Length);
        Assert.Equal(2, text.Split("Carry(", StringSplitOptions.None).Length);
        if(hoisted)
        {
            Assert.StartsWith("scoped ref int __e1 = ref GetRef();\n", text, StringComparison.Ordinal);
            Assert.True(text.IndexOf("Change();", StringComparison.Ordinal) < text.IndexOf("Carry(", StringComparison.Ordinal), text);
            Assert.Contains(", ref __e1, ", text, StringComparison.Ordinal);
        }
        else if(valued)
        {
            Assert.Contains("new MistIndexLocation<int>(ref GetRef())", text, StringComparison.Ordinal);
            Assert.Contains("ref MistIndexLocation<int>.Reference(__e1)", text, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith("ref var __e1 = ref GetRef();\n", text, StringComparison.Ordinal);
            Assert.Contains(", ref __e1, ", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RoutedRefResultKeepsItsLocation(bool returned)
    {
        var (call, slot) = LaterCall(StaticCall("Mark", slots.Int), slots.Int, slots.Int,
            wrapCarrier: carrier => StaticCall("Carry", carrier.Type, carrier), returnsByRef: true);
        using var routes = SlotRoutes.Enter([slot]);

        var statement = returned
            ? (Statement)new ReturnStatement(call, slots.Int, isRef: true)
            : new LocalDeclarationStatement(new LocalVariable("alias", slots.Int) { IsRef = true }, call);
        var lead = returned ? "return ref " : "ref int alias = ref ";
        Assert.Equal(lead + "(((int)(Mark())) is var __e1 && ((int[])(Carry(new int[m]))) is var __e2"
            + " ? ref Use(__e2.Length, __e1, __e2) : ref MistOwnership.NoMatchingLocation<int>());", Statement(statement));
    }

    [Theory]
    [InlineData("ref call", "GetReceiver()", false)]
    [InlineData("ref call", "GetReceiver()", true)]
    [InlineData("array", "states[GetIndex()]", false)]
    [InlineData("ref indexer", "indexed[0]", false)]
    [InlineData("ref local", "alias", false)]
    [InlineData("ref local", "alias", true)]
    [InlineData("nested field", "GetReceiver().State", false)]
    [InlineData("nested field", "GetReceiver().State", true)]
    [InlineData("class", "GetReceiver()", false)]
    [InlineData("readonly ref", "GetReceiver()", false)]
    public void ReceiverIsBoundBeforeTheArguments(string shape, string receiverText, bool hoisted)
    {
        var receiver = CallReceiver(shape);
        var nothing = slots.Refinements.Built.Type("Void");
        var (call, slot) = LaterCall(StaticCall("Mark", slots.Int), slots.Int, slots.Int,
            wrapCarrier: carrier => hoisted
                ? StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", nothing))
                : StaticCall("Carry", carrier.Type, carrier), instance: receiver);
        using var routes = SlotRoutes.Enter([slot]);

        var statement = Statement(CallStatement(call, valued: false));
        var expression = Statement(CallStatement(call, valued: true));
        foreach(var text in new[] { statement, expression })
        {
            Assert.Equal(2, text.Split(receiverText, StringSplitOptions.None).Length);
            Assert.True(text.IndexOf(receiverText, StringComparison.Ordinal) < text.IndexOf("Mark()", StringComparison.Ordinal), text);
            Assert.True(text.IndexOf("Mark()", StringComparison.Ordinal) < text.IndexOf("Carry(", StringComparison.Ordinal), text);
            Assert.Matches(@"__e1\)?\.Use\(", text);
        }

        if(hoisted)
        {
            var declaration = $"scoped ref State __e1 = ref {receiverText};";
            Assert.StartsWith(declaration, statement, StringComparison.Ordinal);
            Assert.StartsWith(declaration, expression, StringComparison.Ordinal);
            Assert.True(expression.IndexOf("Mark()", StringComparison.Ordinal) < expression.IndexOf("Change();", StringComparison.Ordinal), expression);
            Assert.True(expression.IndexOf("Change();", StringComparison.Ordinal) < expression.IndexOf("Carry(", StringComparison.Ordinal), expression);
        }
        else if(shape == "class")
        {
            Assert.StartsWith($"var __e1 = {receiverText};", statement, StringComparison.Ordinal);
            Assert.Contains($"{receiverText} switch", expression, StringComparison.Ordinal);
        }
        else if(shape == "readonly ref")
        {
            Assert.StartsWith($"ref readonly var __e1 = ref {receiverText};", statement, StringComparison.Ordinal);
            Assert.Contains($"Unsafe.AsRef(in {receiverText})", expression, StringComparison.Ordinal);
            Assert.Contains(".ReadonlyReference(__e1).Use(", expression, StringComparison.Ordinal);

            using var names = TypeNames.Defer();
            var deferred = Statement(CallStatement(call, valued: true));
            var resolved = NameResolution.Resolve(
                [
                    new GeneratedSource("Plain.cs", $"class Plain {{ void M() {{ {deferred} }} }}", []),
                    new GeneratedSource("Shadow.cs", $"class Shadow {{ void M(int System) {{ {deferred} }} }}", []),
                ],
                new NamespaceIndex());

            Assert.Contains($"ref System.Runtime.CompilerServices.Unsafe.AsRef(in {receiverText})", resolved[0], StringComparison.Ordinal);
            Assert.Contains($"ref global::System.Runtime.CompilerServices.Unsafe.AsRef(in {receiverText})", resolved[1], StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith($"ref var __e1 = ref {receiverText};", statement, StringComparison.Ordinal);
            Assert.Contains($"new MistIndexLocation<State>(ref {receiverText})", expression, StringComparison.Ordinal);
            Assert.Contains(".Reference(__e1).Use(", expression, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("array", false, false)]
    [InlineData("array", true, false)]
    [InlineData("array", false, true)]
    [InlineData("array", true, true)]
    [InlineData("class field", false, false)]
    [InlineData("class field", true, false)]
    [InlineData("static field", false, false)]
    [InlineData("static field", true, false)]
    [InlineData("bare static field", false, true)]
    [InlineData("bare static field", true, true)]
    public void ReceiverKeepsItsStorageAcrossAnAwaitedCarrier(string shape, bool valued, bool hoisted)
    {
        var model = slots.Refinements.Built;
        var pause = StaticCall("Pause", slots.Int);
        model.Model.TaskDrops.RecordDrop(pause.Method!);
        var (call, slot) = LaterCall(StaticCall("Mark", slots.Int), slots.Int, slots.Int,
            wrapCarrier: carrier => hoisted
                ? StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", model.Type("Void")), pause)
                : StaticCall("Carry", carrier.Type, carrier, pause), instance: CallReceiver(shape));
        using var routes = SlotRoutes.Enter([slot]);
        using var promotion = AsyncPromotion.Enter(model.Model);

        var text = Statement(CallStatement(call, valued));

        var (capture, access, effect) = shape switch
        {
            "array" => ("MistArrayLocation.Capture(states, GetIndex())", "__e1.Array[__e1.Index]", "GetIndex()"),
            "class field" => ("(GetBox() ?? throw new System.NullReferenceException())", "__e1.State", "GetBox()"),
            _ => ("System.Runtime.CompilerServices.Unsafe.IsNullRef(in Store.State)", "Store.State", "IsNullRef"),
        };
        if(valued && !hoisted)
        {
            Assert.StartsWith($"int result = ({capture} switch {{ var __e1 =>", text, StringComparison.Ordinal);
        }
        else
        {
            Assert.StartsWith($"var __e1 = {capture};", text, StringComparison.Ordinal);
        }

        Assert.Equal(2, text.Split(effect, StringSplitOptions.None).Length);
        Assert.True(text.IndexOf("Mark()", StringComparison.Ordinal) < text.IndexOf("await Pause()", StringComparison.Ordinal), text);
        if(hoisted)
        {
            Assert.True(text.IndexOf("Mark()", StringComparison.Ordinal) < text.IndexOf("Change();", StringComparison.Ordinal), text);
            Assert.True(text.IndexOf("Change();", StringComparison.Ordinal) < text.IndexOf("await Pause()", StringComparison.Ordinal), text);
        }

        Assert.Contains($"{access}.Use(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MistIndexLocation", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public void ByRefArgumentKeepsItsArrayElementAcrossAnAwaitedCarrier(bool valued, bool hoisted, bool readOnly)
    {
        var model = slots.Refinements.Built;
        var pause = StaticCall("Pause", slots.Int);
        model.Model.TaskDrops.RecordDrop(pause.Method!);
        var location = new IndexExpression(HandBuiltModel.Node(),
            StaticCall("GetValues", slots.ArrayOf(UnknownType.Instance)), StaticCall("GetIndex", slots.Int), slots.Int);
        var modifier = new ParameterModifier(false, true, default, readOnly ? ByRefDirection.In : ByRefDirection.Ref);
        var (call, slot) = LaterCall(location, slots.Int, slots.Int, modifier, carrier => hoisted
            ? StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", model.Type("Void")), pause)
            : StaticCall("Carry", carrier.Type, carrier, pause));
        using var routes = SlotRoutes.Enter([slot]);
        using var promotion = AsyncPromotion.Enter(model.Model);

        var text = Statement(CallStatement(call, valued));

        var capture = $"MistArrayLocation.Capture(GetValues(), GetIndex(){(readOnly ? ", readOnly: true" : "")})";
        Assert.StartsWith(valued && !hoisted ? $"int result = ({capture} switch {{ var __e1 =>" : $"var __e1 = {capture};",
            text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split("GetValues()", StringSplitOptions.None).Length);
        Assert.Equal(2, text.Split("GetIndex()", StringSplitOptions.None).Length);
        if(hoisted)
        {
            Assert.True(text.IndexOf("Change();", StringComparison.Ordinal) < text.IndexOf("await Pause()", StringComparison.Ordinal), text);
        }

        Assert.Contains($", {(readOnly ? "in" : "ref")} __e1.Array[__e1.Index], ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MistIndexLocation", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbsorbedStaticFieldKeepsTheSelectedStorageAcrossAnAwait(bool hoisted)
    {
        var model = slots.Refinements.Built;
        var ancestor = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Base<>"), "K", slots.Int);
        var outer = (StructType)HandBuiltSlots.Generic(HandBuiltModel.Struct("Outer<>"), "M", slots.Int);
        outer.BaseType = slots.Closed(ancestor, slots.Literal(5));
        var field = new Field("F", slots.Int, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = ancestor };
        var capture = slots.Capture(new LocalVariable("selected", slots.Int));
        var refinements = new SlotRefinements();
        refinements.Keep(capture, IntegralSet.Everything);
        var receiver = new TypeReferenceExpression(HandBuiltModel.Node(), slots.Closed(ancestor, capture.Value));
        var location = new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, ancestor, []));
        var pause = StaticCall("Pause", slots.Int);
        model.Model.TaskDrops.RecordDrop(pause.Method!);
        var direction = hoisted ? ByRefDirection.In : ByRefDirection.Ref;
        var modifier = new ParameterModifier(false, true, default, direction);
        var (call, slot) = LaterCall(location, slots.Int, slots.Int, modifier, carrier => hoisted
            ? StaticCall("Carry", carrier.Type, carrier, StaticCall("Change", model.Type("Void")), pause)
            : StaticCall("Carry", carrier.Type, carrier, pause));
        using var routes = SlotRoutes.Enter([slot, ancestor.TypeParametersList[0], outer.TypeParametersList[0]]);
        using var predicates = SlotPredicates.Enter(refinements);
        using var anchors = SlotAnchors.Enter([]);
        using var enclosing = BodyEmitter.Within(outer);
        using var copying = BodyEmitter.CopyingStatics(outer, ancestor);
        using var holder = SlotReach.OfAbsorbingHolder(outer);
        using var promotion = AsyncPromotion.Enter(model.Model);

        var text = Statement(CallStatement(call, valued: true));

        var match = "EqualityComparer<int>.Default.Equals(selected, 5)";
        Assert.Equal(2, text.Split(match, StringSplitOptions.None).Length);
        Assert.Contains(".__StaticsOf(__holderǀ__M) : null", text, StringComparison.Ordinal);
        Assert.Contains(".__StaticsOf(selected)", text, StringComparison.Ordinal);
        Assert.True(text.IndexOf(match, StringComparison.Ordinal) < text.IndexOf("await Pause()", StringComparison.Ordinal), text);
        Assert.Contains($"{(hoisted ? "in" : "ref")} (__e2.Copy is not null ? ref __e2.Copy!.F : ref __e2.Original!.F)", text, StringComparison.Ordinal);
    }

    private Expression CallReceiver(string shape)
    {
        var state = HandBuiltModel.Struct("State");
        switch(shape)
        {
            case "array":
                return new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Closed(slots.Array, state, UnknownType.Instance), "states"),
                    StaticCall("GetIndex", slots.Int), state);
            case "ref indexer":
                var indexed = HandBuiltModel.Class("Indexed");
                return new IndexExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(indexed, "indexed"), HandBuiltModel.Literal(slots.Int, 0L), state)
                {
                    Indexer = new Indexer(state, [new Parameter("index", slots.Int)], new MemberModifiers { IsRef = true }) { DeclaringType = indexed },
                };
            case "ref local":
                return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("alias", state) { IsRef = true });
            case "nested field":
                var wrapper = HandBuiltModel.Struct("Wrapper");
                var field = new Field("State", state, default, default) { DeclaringType = wrapper };
                return new MemberAccessExpression(HandBuiltModel.Node(), RefReceiver(wrapper), field.Name, state, member: new FieldResult(field, wrapper, []));
            case "class":
                return StaticCall("GetReceiver", HandBuiltModel.Class("State"));
            case "class field":
                var box = HandBuiltModel.Class("Box");
                var stored = new Field("State", state, default, default) { DeclaringType = box };
                return new MemberAccessExpression(HandBuiltModel.Node(), StaticCall("GetBox", box), stored.Name, state, member: new FieldResult(stored, box, []));
            case "static field":
            case "bare static field":
                var store = HandBuiltModel.Class("Store");
                var fieldStorage = new Field("State", state, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = store };
                return shape == "static field"
                    ? new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), store),
                        fieldStorage.Name, state, member: new FieldResult(fieldStorage, store, []))
                    : new FieldReferenceExpression(HandBuiltModel.Node(), fieldStorage);
            default:
                return RefReceiver(state, readOnly: shape == "readonly ref");
        }
    }

    private static InvocationExpression RefReceiver(ConcreteType type, bool readOnly = false)
    {
        var node = HandBuiltModel.Node();
        var method = new Method("GetReceiver", type, [], new MemberModifiers { IsStatic = true, IsRef = true, ReturnsReadonlyRef = readOnly });
        return new InvocationExpression(node, new MethodReferenceExpression(node, method, []), [], type, method, []);
    }

    private TupleLiteralExpression ContextualTuple(Expression first, Expression second)
    {
        var model = slots.Refinements.Built;
        var optional = model.Interner.GetOrCreateUnionType([model.Type("String"), model.Type("Void")]);
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var inner = new TupleLiteralExpression(HandBuiltModel.Node(), [absent, second], [],
            model.Interner.GetOrCreateTupleType([optional, slots.Int]));
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, inner], [],
            model.Interner.GetOrCreateTupleType([slots.Int, inner.Type]));
    }

    private static InvocationExpression StaticCall(string name, IMistType result, params Expression[] arguments)
    {
        var parameters = arguments.Select((argument, i) => new Parameter($"arg{i}", argument.Type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true });
        var target = new MethodReferenceExpression(HandBuiltModel.Node(), method, []);
        return new InvocationExpression(HandBuiltModel.Node(), target, arguments, result, method, [.. arguments.Select(argument => argument.Type)]);
    }

    private static Statement CallStatement(InvocationExpression call, bool valued)
    {
        return valued ? new LocalDeclarationStatement(new LocalVariable("result", call.Type), call) : new ExpressionStatement(call);
    }

    private UnaryExpression Negate(Expression value)
    {
        return new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, value, slots.Int);
    }

    private (InvocationExpression Call, TypeParameter Slot) LaterCall(
        Expression first, IMistType target, IMistType result, ParameterModifier firstModifier = default,
        Func<Expression, Expression>? wrapCarrier = null, Expression? trailing = null, IMistType? firstDeclaration = null,
        bool returnsByRef = false, Expression? instance = null)
    {
        var n = slots.Dependent("N");
        var parameters = new List<Parameter> { new("first", firstDeclaration ?? target, firstModifier), new("array", slots.ArrayOf(n)) };
        if(trailing is not null)
        {
            parameters.Add(new Parameter("trailing", trailing.Type));
        }

        var method = new Method("Use", result, parameters, new MemberModifiers { IsStatic = instance is null, IsRef = returnsByRef })
        {
            Scope = new Scope(null),
            DeclaringType = instance?.Type as MemberType,
        };
        method.TypeParametersList.Add(n);
        n.DeclaringMethod = method;
        var capture = slots.Capture(new LocalVariable("m", slots.Int));
        var array = slots.Create(capture);
        var carrier = wrapCarrier?.Invoke(array) ?? array;
        Expression receiver = instance is null
            ? new MethodReferenceExpression(HandBuiltModel.Node(), method, [capture.Value])
            : new MemberAccessExpression(HandBuiltModel.Node(), instance, method.Name, result, [capture.Value], member: new MethodGroupResult([method]));
        var arguments = trailing is null ? new[] { first, carrier } : [first, carrier, trailing];
        var parameterTypes = trailing is null ? new[] { target, carrier.Type } : [target, carrier.Type, trailing.Type];

        return (new InvocationExpression(HandBuiltModel.Node(), receiver, arguments, result, method, parameterTypes), n);
    }

    private static string Render(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return Normalize(text);
    }

    private static string Statement(Statement statement)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return Normalize(writer.ToString());
    }

    private static string Normalize(string text)
    {
        return string.Join("\n", text.ReplaceLineEndings("\n").Trim().Split('\n').Select(line => line.Trim()));
    }
}