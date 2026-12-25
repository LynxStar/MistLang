using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ReplacementLifetimeAccessorEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AConditionalAutoSetterReceivesTheStateOnlyWhenTheReceiverIsPresent()
    {
        var value = Relevant("Counted");
        var property = AutoProperty(f.Box, value);
        f.AddSourceTypes(f.Box, value);
        var node = HandBuiltModel.Node();
        var receiver = Ref(f.Local("target", f.Optional(f.Box)));
        var optional = f.Optional(value);
        var target = new MemberAccessExpression(node, receiver, property.Name, optional,
            isConditional: true, member: new PropertyResult(property, f.Box, []))
        {
            BoundReceiverType = f.Box,
        };
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), optional);

        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("target?.ǀstoreProperty_Slot = MistConstruction.Read<Probe.Counted>(", emitted);
        Assert.Contains(", true)) is { }", emitted);
    }

    [Fact]
    public void AStructAutoPropertyUsesTheReceiversStateWithoutAddingAField()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var property = AutoProperty(holder, value);
        f.AddSourceTypes(holder, value);
        var node = HandBuiltModel.Node();
        var owner = f.Local("holder", holder);
        var target = new MemberAccessExpression(node, Ref(owner), property.Name, value, member: new PropertyResult(property, holder, []));
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var body = Emitted(HandBuiltModel.Block(Declare(owner, new DefaultExpression(node, holder)), Run(assignment),
            Declare(f.Local("result", value), target)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics, self: holder);

        var key = ConstructionLowering.PropertyKey(property);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.DoesNotContain("ǀconstructedProperty_Slot", writer.ToString());
        Assert.Contains($"ǀgetter.Call.Receiver.Field({key})", writer.ToString());
        Assert.Contains("ǀstoreProperty_Slot = MistConstruction.StoreProperty(", body);
        Assert.Contains("MistConstruction.BeforeGetter(\"Slot\", MistConstruction.State.Share(ref ", body);
        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref field, ref MistConstruction.State.Field(ref ǀreceiver, " + key, writer.ToString());
        Assert.Contains(".Drop();", writer.ToString());
    }

    [Fact]
    public void AConstructorReplacesAGetOnlyStructPayloadThroughItsConstructionState()
    {
        var value = Relevant("Counted");
        var property = new Property("Slot", value, default) { DeclaringType = f.Box, Getter = new PropertyAccessor { IsAuto = true } };
        f.Box.PropertiesList.Add(property);
        f.AddSourceTypes(f.Box, value);
        var node = HandBuiltModel.Node();
        var target = new MemberAccessExpression(node, new ThisExpression(node, f.Box), property.Name, value, member: new PropertyResult(property, f.Box, []));
        var constructor = new Constructor(f.Box.Name, f.Box, [], default)
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(node, target, new DefaultExpression(node, value), value))),
        };
        f.Box.ConstructorsList.Add(constructor);

        var emitted = EmittedMethod(constructor, f.Box);

        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref this.__fieldλSlot, ref this.ǀconstructedProperty_Slot), ", emitted);
        Assert.Contains(".Drop();", emitted);
    }

    [Fact]
    public void AStructSetterCalledWithoutStagedStateStillReleasesADisplacedReference()
    {
        var holder = Relevant("Holder");
        var property = new Property("Slot", f.Shared, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        holder.PropertiesList.Add(property);
        f.AddSourceTypes(holder);
        var writer = new CSharpWriter();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag(), self: holder);

        Assert.Matches(@"TryEnterSetter\(""property\.Slot"", out var ǀsetter\)\)\s*\{\s*MistExchange\.Assign<Shared>\(ref field, value, .+\.Drop\(\);.+\s*return;", writer.ToString());
    }

    [Fact]
    public void AnAbsorbedGetOnlyPropertyOverDeclaredStorageGainsNoSetter()
    {
        var holder = Relevant("Holder");
        var wider = Relevant("Wider");
        var property = new Property("Slot", f.Shared, default) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true } };
        var plain = new Property("Count", f.Int32, default) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true } };

        Assert.Same(property, StructFlattener.Inheritable(property, wider));
        Assert.NotNull(StructFlattener.Inheritable(plain, wider).Setter);
    }

    [Fact]
    public void ATemporaryStructIndexerReceivesTheCapturedStateAfterEvaluatingTheIndex()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var indexer = FieldIndexer(holder, value);
        var node = HandBuiltModel.Node();
        var constructor = new Constructor(holder.Name, holder, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        holder.ConstructorsList.Add(constructor);
        f.AddSourceTypes(holder, value);
        var creation = new NewExpression(node, holder, [], constructor, [], []);
        var read = new IndexExpression(node, creation, HandBuiltModel.Literal(f.Int32, 7), value)
        {
            Indexer = indexer,
            ParameterType = f.Int32,
        };

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), read)));

        Assert.Matches(@"MistOwnership\.Taken\((__e\d+) = MistConstruction\.Store\(MistConstruction\.Result\(MistConstruction\.Begin\(out var (__e\d+)\), new Probe\.Holder\(\2\)\), out (__e\d+)\), ref __e\d+\), \3\) is var (__e\d+) \?"
            + @" MistConstruction\.GetterResult<Probe\.Counted>\(MistConstruction\.BeforeGetter\(\), \4\.Value\[MistConstruction\.IndexReceiver<int>\(7, ""\[\]"", \4\.Constructed\)\][\s\S]*if \(\3\) \{ \1\.Drop\(\); \}", emitted);
    }

    [Fact]
    public void AnArrayElementPropertyStoreAndGetterUseTheElementState()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var property = AutoProperty(holder, value);
        f.AddSourceTypes(holder, value);
        var items = ArrayOf(holder);
        var node = HandBuiltModel.Node();
        var target = ReadProperty(Element(items, holder), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);

        var emitted = Emitted(HandBuiltModel.Block(Run(assignment),
            Declare(f.Local("result", value), ReadProperty(Element(items, holder), property))));

        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? \(\1\.Value\.ǀstoreProperty_Slot = "
            + @"MistConstruction\.StoreProperty\(.+, ref \1\.Constructed, ""property\.Slot""\)\)", emitted);
        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? MistConstruction\.GetterResult<Probe\.Counted>"
            + @"\(MistConstruction\.BeforeGetter\(""Slot"", MistConstruction\.State\.Share\(ref \1\.Constructed\)\), \1\.Value\.Slot,", emitted);
    }

    [Fact]
    public void AConditionalStructGetterPassesStateOnlyOnThePresentBranch()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var property = AutoProperty(holder, value);
        f.AddSourceTypes(holder, value);
        var node = HandBuiltModel.Node();
        var owner = f.Local("holder", f.Optional(holder));
        var optional = f.Optional(value);
        var read = new MemberAccessExpression(node, Ref(owner), property.Name, optional,
            isConditional: true, member: new PropertyResult(property, holder, []))
        {
            BoundReceiverType = holder,
        };

        var emitted = Emitted(HandBuiltModel.Block(Declare(owner, new DefaultExpression(node, owner.Type)),
            Declare(f.Local("result", optional), read)));

        Assert.Matches(@"is \(\{ \} (__e\d+), var (__e\d+)\) \? MistConstruction\.GetterResult<Probe\.Counted\?>"
            + @"\(MistConstruction\.BeforeGetter\(""Slot"", \2\), \1\.Slot, ""Slot""\) : default", emitted);
    }

    [Fact]
    public void AGetterOnAPropertyResultUsesTheInnerGettersReturnedState()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var wrapper = Relevant("Wrapper");
        var slot = AutoProperty(holder, value);
        var child = AutoProperty(wrapper, holder, "Child");
        f.AddSourceTypes(wrapper, holder, value);
        var owner = f.Local("wrapper", wrapper);
        var read = ReadProperty(ReadProperty(Ref(owner), child), slot);

        var emitted = Emitted(HandBuiltModel.Block(Declare(owner, new DefaultExpression(HandBuiltModel.Node(), wrapper)),
            Declare(f.Local("result", value), read)));

        Assert.Matches(@"MistConstruction\.GetterResult<Probe\.Holder>\(.+, wrapper\.Child, ""Child""\) is var (__e\d+) \? "
            + @"MistConstruction\.GetterResult<Probe\.Counted>\(MistConstruction\.BeforeGetter\(""Slot"", \1\.Constructed\), \1\.Value\.Slot,", emitted);
    }

    [Fact]
    public void AnArrayElementIndexerReadsTheLocationAfterTheIndexArgument()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var indexer = FieldIndexer(holder, value);
        f.AddSourceTypes(holder, value);
        var items = ArrayOf(holder);
        var method = new Method("EvaluateIndex", f.Int32, [new Parameter("items", items.Type)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
        };
        var read = new IndexExpression(HandBuiltModel.Node(), Element(items, holder), f.Call(method, Ref(items)), value)
        {
            Indexer = indexer,
            ParameterType = f.Int32,
        };

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), read)));

        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? MistConstruction\.GetterResult<Probe\.Counted>"
            + @"\(MistConstruction\.BeforeGetter\(\), \1\.Value\[MistConstruction\.IndexReceiver<int>\([^,]+EvaluateIndex\(items\), ""\[\]"", "
            + @"MistConstruction\.State\.Share\(ref \1\.Constructed\)\)\]", emitted);
    }

    [Fact]
    public void ACountedIndexerStagesReceiverStateAfterTheOffsetAndCountReads()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var indexer = FieldIndexer(holder, value);
        var count = new Property("Count", f.Int32, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(f.Int32, 1) },
        };
        holder.PropertiesList.Add(count);
        f.AddSourceTypes(holder, value);
        var items = ArrayOf(holder);
        var indexType = f.Model.Type("Index");
        var method = new Method("EvaluateIndex", indexType, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var read = new IndexExpression(HandBuiltModel.Node(), Element(items, holder), f.Call(method), value)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, f.Int32, count),
        };

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), read)));

        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? MistConstruction\.GetterResult<Probe\.Counted>"
            + @"\(MistConstruction\.BeforeGetter\(\), \1\.Value\[MistConstruction\.IndexReceiver<int>\(.+EvaluateIndex\(\)\)\)\.GetOffset\(\1\.Value\.Count\), "
            + @"""\[\]"", MistConstruction\.State\.Share\(ref \1\.Constructed\)\)\]", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AComputedSetterUsesTheIncomingValueAndWritableReceiverState(bool expressionBody)
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var field = new Field("Stored", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var node = HandBuiltModel.Node();
        var parameter = f.Local("value", value);
        var store = Store(field, Ref(parameter));
        var property = new Property("Slot", value, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { ExpressionBody = Ref(field) },
            Setter = new PropertyAccessor
            {
                ValueParameter = parameter,
                Body = expressionBody ? null : HandBuiltModel.Block(Run(store)),
                ExpressionBody = expressionBody ? store : null,
            },
        };
        holder.PropertiesList.Add(property);
        f.AddSourceTypes(holder, value);
        var target = ReadProperty(Element(ArrayOf(holder), holder), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var body = Emitted(HandBuiltModel.Block(Declare(f.Local("assigned", value), assignment)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics, self: holder);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("MistConstruction.EnterSetter(\"property.Slot\")", emitted);
        Assert.Contains("MistConstruction.State.Field(ref ǀaccessorReceiver, \"Probe.Holder.Stored\")", emitted);
        Assert.Matches(@"var (ǀconstructed___e\d+) = \w+\.HasArgument\(0\);[\s\S]*MistConstruction\.Read<Probe\.Counted>\(value, \1\)", emitted);
        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? \(\(\1\.Value\.Slot = MistConstruction\.StageSetter"
            + @"\(.+, ""property\.Slot"", MistConstruction\.State\.Share\(ref \1\.Constructed\), out var (__e\d+)\)\) is var _ \? \2 : default\)", body);
    }

    [Fact]
    public void AComputedClassSetterUsesTheIncomingValueState()
    {
        var value = Relevant("Counted");
        var node = HandBuiltModel.Node();
        var field = new Field("Stored", value, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var property = ComputedProperty(f.Box, field);
        f.AddSourceTypes(f.Box, value);
        var target = ReadProperty(Ref(f.Local("holder", f.Box)), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var body = Emitted(HandBuiltModel.Block(Run(assignment)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        var key = ConstructionLowering.SetterKey(property);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"holder\.Slot = MistConstruction\.StageSetter\(MistConstruction\.Read<Probe\.Counted>\(.+, true\), "
            + key + @", true, out var ", body);
        Assert.Contains($"MistConstruction.EnterSetter({key})", writer.ToString());
        Assert.Matches(@"var (ǀconstructed___e\d+) = \w+\.HasArgument\(0\);[\s\S]*MistConstruction\.Read<Probe\.Counted>\(value, \1\)", writer.ToString());
    }

    [Fact]
    public void ACoalescingSetterStagesTheValueOnlyOnTheFallback()
    {
        var value = Relevant("Counted");
        var optional = f.Optional(value);
        var field = new Field("Stored", optional, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var property = ComputedProperty(f.Box, field);
        f.AddSourceTypes(f.Box, value);
        var node = HandBuiltModel.Node();
        var target = ReadProperty(Ref(f.Local("holder", f.Box)), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value, isCoalescing: true);

        var body = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Matches(@"holder\.Slot \?\?= MistConstruction\.StageSetter\(.+true\).*, ""property\.Slot"", true, out _\)", body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractSetterUsesTheImplementationDispatchKey(bool coalesces)
    {
        var value = Relevant("Counted");
        IMistType slot = coalesces ? f.Optional(value) : value;
        var field = new Field("Stored", slot, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var implementation = ComputedProperty(f.Box, field);
        var contract = new AbstractType("Contract", "Probe", null, null, null);
        var property = new Property("Slot", slot, default)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        contract.PropertiesList.Add(property);
        f.AddSourceTypes(f.Box, value, contract);
        var node = HandBuiltModel.Node();
        var target = ReadProperty(Ref(f.Local("holder", contract)), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value, isCoalescing: coalesces);

        var body = Emitted(HandBuiltModel.Block(Run(assignment), Declare(f.Local("read", slot), target)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        PropertyEmitter.Emit(implementation, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var operation = coalesces ? "??=" : "=";
        Assert.Matches($@"holder is var (__e\d+) \? [^\n]*\1\.Slot {Regex.Escape(operation)} MistConstruction\.StageSetter"
            + @"\(.+, ""property.Slot"", MistConstruction\.BoxedReceiver\(\1\), out ", body);
        Assert.Matches(@"holder is var (__e\d+) \? MistConstruction\.GetterResult<[^>]+>"
            + @"\(MistConstruction\.BeforeGetter\(""Slot"", MistConstruction\.BoxedReceiver\(\1\)\), \1\.Slot, ""Slot""\)", body);
        Assert.Contains("MistConstruction.EnterSetter(\"property.Slot\")", writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATrackedStructCarriesItsStateIntoAnAbstractSlot(bool explicitCast)
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var contract = new AbstractType("Contract", "Probe", null, null, null);
        _ = AutoProperty(holder, value);
        f.AddSourceTypes(holder, value, contract);
        var node = HandBuiltModel.Node();
        var source = f.Local("source", holder);
        var target = f.Local("target", contract);
        Expression valueToBox = explicitCast ? new CastExpression(node, Ref(source), contract, [], contract) : Ref(source);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, new DefaultExpression(node, holder)), Declare(target, valueToBox)));

        Assert.Matches(@"Read<Probe\.Holder>\(source, ǀconstructed___e\d+\) is var (__e\d+) \? "
            + @"MistConstruction\.RecordBox\(\(Probe\.Contract\)\1\.Value, \1\.Constructed\)", emitted);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnOrdinaryAbstractCallPassesStateForTrackedBoxes(bool returnsValue, bool tracksReceiver)
    {
        var value = Relevant("Counted");
        var holder = tracksReceiver ? Relevant("Holder") : HandBuiltModel.Struct("Holder");
        var contract = new AbstractType("ISource", "Probe", new Scope(null), null, null);
        holder.BaseAbstractTypes.Add(contract);

        var result = returnsValue ? f.Int32 : f.Void;
        var method = new Method("Store", result, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(method);
        f.AddSourceTypes(value, holder, contract);
        var node = HandBuiltModel.Node();
        var callee = new MemberAccessExpression(node, Ref(f.Local("source", contract)), method.Name, result);
        var call = new InvocationExpression(node, callee, [], result, method, []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        TypeEmitter.EmitInterfaceMethod(method, writer, diagnostics);
        var body = Emitted(HandBuiltModel.Block(Run(call)));

        Assert.Empty(diagnostics.ToImmutableArray());
        if(tracksReceiver)
        {
            Assert.Contains("Store(MistConstruction.Call ǀconstructionCall)", writer.ToString());
            Assert.Contains("new MistConstruction.DispatchScope(ǀconstructionCall.WithBoxedReceiver(this))", writer.ToString());
            Assert.Contains("source.Store(MistConstruction.Begin(out var ", body);
        }
        else
        {
            Assert.DoesNotContain("MistConstruction", writer.ToString());
            Assert.Contains("source.Store()", body);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractMethodGroupReadsStateFromTheCapturedTarget(bool ordinaryReturn)
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var contract = new AbstractType("Contract", "Probe", null, null, null);
        holder.BaseAbstractTypes.Add(contract);
        _ = AutoProperty(holder, value);
        var result = ordinaryReturn ? (IMistType)f.Int32 : value;
        var method = new Method("Pull", result, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(method);
        f.AddSourceTypes(value, holder, contract, f.Sink);
        var node = HandBuiltModel.Node();
        var read = f.Local("read", f.Model.Interner.GetOrCreateFunctionType([], result));
        var group = new FunctionReferenceExpression(node, Ref(f.Local("source", contract)), method, read.Type);
        var call = new InvocationExpression(node, Ref(read), [], result, null, []);
        var block = HandBuiltModel.Block(Declare(read, group), Declare(f.Local("result", result), call));
        f.Sink.MethodsList.Add(f.Function("RunProbe", block));
        var writer = new CSharpWriter();

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = Emitted(block);
        ConstructionLowering.Emit(writer);

        var resultType = ordinaryReturn ? "int" : "Probe.Counted";
        Assert.Contains($"MistConstruction.Remember<System.Func<{resultType}>>(source.Pull)", body);
        Assert.Contains($"MistConstruction.Invoke<System.Func<{resultType}>, int, {resultType}>", body);
        Assert.Contains("call.WithBoxedReceiver(target.Target)", writer.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ATypePatternSnapshotsTheBoxStateForTheConcreteGetter(bool propertyPattern, bool tagged)
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var contract = new AbstractType("Contract", "Probe", null, null, null);
        var property = AutoProperty(holder, value);
        f.AddSourceTypes(holder, value, contract);
        var node = HandBuiltModel.Node();
        var carrier = tagged ? (UnionType)f.Model.Interner.GetOrCreateUnionType([contract, f.Model.Type("String")]) : null;
        var source = Ref(f.Local("source", carrier ?? (IMistType)contract));
        var concrete = f.Local("concrete", holder);
        var typeTest = new TypeTestPattern(node, holder, propertyPattern ? null : concrete, tagged ? contract : null) { UnionInput = carrier };
        Pattern pattern = propertyPattern ? new PropertyPattern(node, holder, [], concrete, typeTest) : typeTest;
        var test = new IsPatternExpression(node, source, pattern, f.Boolean);
        var read = Declare(f.Local("result", value), ReadProperty(Ref(concrete), property));

        var emitted = Emitted(HandBuiltModel.Block(new IfStatement(test, HandBuiltModel.Block(read), null, conditionBinds: true)));

        var subject = tagged ? @"source\.AsContractOrNull" : "source";
        Assert.Matches(subject + @" is var (__e\d+) and Probe\.Holder(?: \{ \})? concrete"
            + @" && MistConstruction\.BoxedReceiver\(\1\)\.Copy\(\) is var (ǀconstructed___e\d+)\)\)"
            + @"[\s\S]+MistConstruction\.BeforeGetter\(""Slot"", MistConstruction\.State\.Share\(ref \2\)\), concrete\.Slot",
            emitted);
    }

    [Fact]
    public void ACoalescingIndexerReusesTheResolvedIndexForItsSetter()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var optional = f.Optional(value);
        var indexer = FieldIndexer(holder, optional, hasSetter: true);
        var count = new Property("Length", f.Int32, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { ExpressionBody = HandBuiltModel.Literal(f.Int32, 1) },
        };
        holder.PropertiesList.Add(count);
        f.AddSourceTypes(holder, value);
        var node = HandBuiltModel.Node();
        var target = new IndexExpression(node, Element(ArrayOf(holder), holder),
            new DefaultExpression(node, f.Model.Type("Index")), optional)
        {
            Indexer = indexer,
            FromEnd = new CountedIndexer(indexer, f.Int32, count),
        };
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value, isCoalescing: true);

        var body = Emitted(HandBuiltModel.Block(Run(assignment)));

        _ = Assert.Single(Regex.Matches(body, @"\.Length\b"));
        Assert.Matches(@"var (__e\d+) = [^\n]+\.Length[^\n]+;[\s\S]*IndexReceiver<int>\(\1,[\s\S]*\[\1\] = MistConstruction\.StageSetter", body);
    }

    [Fact]
    public void AnIndexerSetterSharesArrayElementStateAfterEvaluatingTheIndex()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var indexer = FieldIndexer(holder, value, hasSetter: true);
        f.AddSourceTypes(holder, value);
        var items = ArrayOf(holder);
        var method = new Method("EvaluateIndex", f.Int32, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var node = HandBuiltModel.Node();
        var target = new IndexExpression(node, Element(items, holder), f.Call(method), value)
        {
            Indexer = indexer,
            ParameterType = f.Int32,
        };
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var body = Emitted(HandBuiltModel.Block(Run(assignment)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        var key = ConstructionLowering.SetterKey(indexer);
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Matches(@"MistConstruction\.Element\(items, 0\) is var (__e\d+) \? \(\(\1\.Value\[[^\]]+EvaluateIndex\(\)\] "
            + @"= MistConstruction\.StageSetter\(.+, ""indexer"", MistConstruction\.State\.Share\(ref \1\.Constructed\)", body);
        Assert.Contains($"MistConstruction.EnterSetter({key})", writer.ToString());
        Assert.Contains("MistConstruction.State.Field(ref ǀaccessorReceiver, \"Probe.Holder.Child\")", writer.ToString());
        Assert.Matches(@"var (ǀconstructed___e\d+) = \w+\.HasArgument\(0\);[\s\S]*MistConstruction\.Read<Probe\.Counted>\(value, \1\)", writer.ToString());
    }

    [Fact]
    public void AComputedStructInitializerUsesTheConstructorsReturnedState()
    {
        var value = Relevant("Counted");
        var holder = Relevant("Holder");
        var field = new Field("Stored", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var property = ComputedProperty(holder, field);
        var constructor = new Constructor(holder.Name, holder, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        holder.ConstructorsList.Add(constructor);
        f.AddSourceTypes(holder, value);
        var node = HandBuiltModel.Node();
        var initializer = new ObjectInitializerAssignment(node, property.Name, new DefaultExpression(node, value), value,
            member: new PropertyResult(property, holder, []));
        var creation = new NewExpression(node, holder, [], constructor, [initializer], []);

        var body = Emitted(HandBuiltModel.Block(Declare(f.Local("result", holder), creation)));

        Assert.Matches(@"MistConstruction\.Result\(MistConstruction\.Begin\(out var (__e\d+)\), new Probe\.Holder\(\1\) "
            + @"\{ Slot = \1\.InitializeSetter\(MistConstruction\.Read<Probe\.Counted>\(.+, true\), ""property\.Slot""\) \}\)", body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASetterCarriesProvenanceWhenEitherAccessorSuspends(bool setterSuspends)
    {
        var value = Relevant("Counted");
        var node = HandBuiltModel.Node();
        var field = new Field("Stored", value, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        var parameter = f.Local("value", value);
        var store = Run(Store(field, Ref(parameter)));
        var read = Return(Ref(field));
        var suspend = Run(f.Call(f.Risky));
        var property = new Property("Slot", value, default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { Body = setterSuspends ? HandBuiltModel.Block(read) : HandBuiltModel.Block(suspend, read) },
            Setter = new PropertyAccessor
            {
                ValueParameter = parameter,
                Body = setterSuspends ? HandBuiltModel.Block(suspend, store) : HandBuiltModel.Block(store),
            },
        };
        f.Box.PropertiesList.Add(property);
        f.AddSourceTypes(f.Box, value, f.Sink);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        var target = ReadProperty(Ref(f.Local("holder", f.Box)), property);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var body = Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), assignment)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.EnterSetter(\"property.Slot\"", writer.ToString());
        if(setterSuspends)
        {
            Assert.Contains("MistConstruction.Await(holder.__Set_Slot_0(MistConstruction.StageSetter(", body);
            Assert.Contains("MistConstruction.Return(ǀconstructionCall, (value, ǀconstructionCall.HasArgument(0)))", writer.ToString());
        }
        else
        {
            Assert.Contains("holder.Slot = MistConstruction.StageSetter(", body);
            Assert.DoesNotContain("holder.__Get_Slot_", body);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProjectedRefGetterBindsTheSameConstructionStateAsItsField(bool expressionBody)
    {
        var resource = Relevant("Counted");
        var slot = new Field("Stored", resource, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var field = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        var node = HandBuiltModel.Node();
        var target = new MemberAccessExpression(node, Ref(slot), field.Name, field.Type, member: new FieldResult(field, resource, []));
        var property = new Property("Id", f.Int32, new MemberModifiers { IsStatic = true, IsRef = true })
        {
            DeclaringType = f.Box,
            Getter = expressionBody
                ? new PropertyAccessor { ExpressionBody = target }
                : new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(target, field.Type, isRef: true)) },
        };
        f.Box.FieldsList.Add(slot);
        resource.FieldsList.Add(field);
        f.Box.PropertiesList.Add(property);
        var alias = new LocalVariable("selected", field.Type) { IsRef = true };
        var caller = HandBuiltModel.Block(
            Declare(alias, new PropertyReferenceExpression(node, property)),
            Run(Assign(alias, HandBuiltModel.Literal(f.Int32, 0))));
        f.Box.MethodsList.Add(new Method("Put", f.Void, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box, Body = caller });
        f.AddSourceTypes(f.Box, resource);

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);
        var emitted = Emitted(caller);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.GetterReturn(\"Id\")", writer.ToString());
        Assert.Contains("MistConstruction.ReturnReference(ǀconstructionCall", writer.ToString());
        Assert.Matches(@"ref int selected = ref MistConstruction\.ReturnLocation\((__e\d+), MistConstruction\.GetterLocation\(.+\);\s*"
            + @"ref MistConstruction\.State (ǀconstructed___e\d+) = ref \1\.ResultReference;[\s\S]*MistConstruction\.Assign\(MistConstruction\.Locate\(ref selected, ref \2\)", emitted);
    }

    private Property ComputedProperty(ConcreteType owner, Field field)
    {
        var parameter = f.Local("value", field.Type);
        var property = new Property("Slot", field.Type, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { ExpressionBody = Ref(field) },
            Setter = new PropertyAccessor { ValueParameter = parameter, ExpressionBody = Store(field, Ref(parameter)) },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private LocalVariable ArrayOf(StructType holder)
    {
        return f.Local("items", f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [holder]));
    }

    private IndexExpression Element(LocalVariable items, StructType holder)
    {
        return new IndexExpression(HandBuiltModel.Node(), Ref(items), HandBuiltModel.Literal(f.Int32, 0), holder);
    }

    private static MemberAccessExpression ReadProperty(Expression receiver, Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, property.Type,
            member: new PropertyResult(property, property.DeclaringType!, []));
    }

    private Indexer FieldIndexer(StructType holder, IMistType value, bool hasSetter = false)
    {
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var parameter = f.Local("value", value);
        var indexer = new Indexer(value, [new Parameter("index", f.Int32)], default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { ExpressionBody = new FieldReferenceExpression(HandBuiltModel.Node(), field) },
            Setter = hasSetter ? new PropertyAccessor { ValueParameter = parameter, ExpressionBody = Store(field, Ref(parameter)) } : null,
        };
        holder.IndexersList.Add(indexer);
        return indexer;
    }

    private StructType Relevant(string name)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        return type;
    }

    private static Property AutoProperty(ConcreteType owner, StructType type, string name = "Slot")
    {
        var property = new Property(name, type, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
    }
}