using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SlotHandoffEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly LocalVariable box;

    public SlotHandoffEmissionTests()
    {
        box = new LocalVariable("box", f.Holder);
    }

    [Theory]
    [InlineData("ForEach", "LendAction", false)]
    [InlineData("FindAll", "LendPredicate", true)]
    public void AStoredListMethodGroupLendsItsElementsToTheCallback(string member, string adapter, bool finds)
    {
        var list = new ClassType("List<>", "Standard", new Scope(null), null, null) { StoredByTarget = true };
        list.TypeParametersList.Add(new TypeParameter("T", 0, list.Scope, list));
        var closed = f.Model.Interner.GetOrCreateConstructedType(list, [f.Shared]);
        var callback = new FunctionType([f.Shared], finds ? f.Boolean : f.Void);
        IMistType result = finds ? closed : f.Void;
        var method = new Method(member, result, [new Parameter("callback", callback)], default) { DeclaringType = list };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), Ref(f.Local("items", closed)), method, new FunctionType([callback], result));
        _ = Hosted(Declare(f.Local("visit", group.Type), group));
        f.AddSourceTypes(f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        Assert.True(ConstructionLowering.CarriesArgument(f.Shared));
        Assert.Contains($".{member}(MistConstruction.{adapter}<", BodyEmitter.Render(group, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "read", 1, 0)]
    [InlineData(true, "read", 1, 0)]
    [InlineData(false, "replace", 0, 1)]
    [InlineData(true, "replace", 0, 1)]
    [InlineData(false, "switch", 1, 1)]
    [InlineData(true, "switch", 1, 1)]
    [InlineData(false, "coalesce", 1, 1)]
    [InlineData(true, "coalesce", 1, 1)]
    public void OnlyAPlainReadOfASlotIsPassedWithoutItsRelease(bool property, string argument, int aliases, int replaced)
    {
        var read = Slot(property, f.Optional(f.Shared));
        var take = Take();
        var passed = argument switch
        {
            "read" => read(),
            "replace" => Emptied(read()),
            _ => f.Selected(argument, read(), Emptied(read())),
        };

        var emitted = Emit(take, passed, Run(f.Call(take, read())));
        var lines = emitted.Split("Take(", StringSplitOptions.None);

        Assert.Equal(aliases, lines[1].Split(", false)", StringSplitOptions.None).Length - 1);
        Assert.Equal(replaced, lines[1].Split("Replace", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AUnionSlotKeepsConstructionStateOnlyForTheValueCopy(bool property)
    {
        var mixed = new UnionType([f.Shared, f.RelevantStruct("Item"), f.Void]);
        var read = Slot(property, mixed);
        var take = TakeValue(mixed);

        var emitted = Emit(take, read(), out var callee);

        Assert.Matches(@"is var (?<pair>\S+) && \k<pair>\.Value.Payload is System.ValueType \? \k<pair> : MistConstruction.Read\(\k<pair>\.Value, false\)", emitted);
        Assert.Contains("HasArgument(0, value.Payload)", callee, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APatternOverMixedStorageOnlyLendsTheReferencePayload(bool reference)
    {
        var item = f.RelevantStruct("Item");
        var mixed = new UnionType([f.Shared, item, f.Void]);
        var binding = f.Local("held", reference ? f.Shared : item);
        var read = Slot(false, mixed);
        var passed = Ref(binding);
        _ = Hosted(Run(f.Is(read(), binding)), Run(f.Call(TakeValue(mixed), passed)));
        f.AddSourceTypes(f.Holder, f.Shared, item, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        Assert.Equal(reference, ConstructionLowering.IsAliasRead(passed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExtensionReceivesTheStateOfWhatItIsPassedAfterItsReceiver(bool handedOver)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = f.Sink,
            CarrierName = "Extensions",
        };
        var type = f.Optional(f.Shared);
        var method = new Method("Look", f.Void, [new Parameter("value", type)], default)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(method);
        var receiver = Ref(f.Local("sink", f.Sink));
        var read = Slot(false, type);
        var caller = Hosted(Run(Invoke(receiver, method, handedOver ? Emptied(read()) : read(), type)), Run(Invoke(receiver, method, read(), type)));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = new CSharpWriter();
        var any = false;
        ExtensionBlockEmitter.Emit(block, body, new DiagnosticBag(), ref any);

        Assert.Equal(3, EmittedMethod(caller).Split("Look(sink, MistConstruction.Begin(", StringSplitOptions.None).Length);
        Assert.Contains("Look(self, MistConstruction.Receive(), value)", body.ToString(), StringComparison.Ordinal);
        Assert.Contains("ǀconstructionCall.HasArgument(0, value)", body.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AClrCallIsMadeOnItsReceiverAndStatesEachReferenceItPasses(bool isClass, bool conditional)
    {
        var caller = Calling(Native(isClass, out var method), method, f.Optional(f.Shared), conditional);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var emitted = EmittedMethod(caller);

        Assert.Contains($"sink{(conditional ? "?" : "")}.Consume(MistConstruction.PassToClr(", emitted, StringComparison.Ordinal);
        Assert.Contains("box.Kept, false)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("read", 1, 0)]
    [InlineData("replace", 0, 1)]
    [InlineData("switch", 1, 1)]
    [InlineData("coalesce", 1, 1)]
    public void AClrCallStatesWhichSelectedReferenceIsHandedOver(string argument, int aliases, int replaced)
    {
        var sink = Native(isClass: true, out var method);
        var type = f.Optional(f.Shared);
        var read = Slot(false, type);
        var passed = argument switch
        {
            "read" => read(),
            "replace" => Emptied(read()),
            _ => f.Selected(argument, read(), Emptied(read())),
        };
        var caller = Hosted(Run(Invoke(sink, method, passed, type)), Run(Invoke(sink, method, read(), type)));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var first = EmittedMethod(caller).Split("PassToClr(", StringSplitOptions.None)[1];

        Assert.Equal(aliases, first.Split(", false)", StringSplitOptions.None).Length - 1);
        Assert.Equal(replaced, first.Split("Replace", StringSplitOptions.None).Length - 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForwardingLambdaPassesTheStateItReceived(bool pattern)
    {
        var type = f.Optional(f.Shared);
        var parameter = f.Local("item", type);
        var binding = f.Local("held", f.Shared);
        var forward = Run(f.Call(Take(), Ref(pattern ? binding : parameter)));
        Statement body = pattern ? new IfStatement(f.Is(Ref(parameter), binding), HandBuiltModel.Block(forward), null, conditionBinds: true) : forward;
        var emitted = EmitLambda(parameter, body);

        Assert.Matches(@"var (?<state>\S+) = \S+\.HasArgument\(0, item\);[\s\S]*Take\(.*\.Argument\(0, .*Read<.*>\(.*?, \k<state>\)", emitted);
    }

    [Fact]
    public void AssigningALambdaParameterForwardsTheNewState()
    {
        var parameter = f.Local("item", f.Optional(f.Shared));
        var emitted = EmitLambda(parameter, Run(Assign(parameter, Made(f.Shared))), Run(f.Call(Take(), Ref(parameter))));

        Assert.Matches(@"Assign\(.*Locate\(ref item, ref (?<state>\w+)\), .*Read<.*>\(new .*Shared\(\), true\)[\s\S]*Take\(.*Read<.*>\(MistOwnership.Handed\(item, ref (?<held>\w+)\), \k<state>\)[\s\S]*finally[\s\S]*if \(\k<held>\)", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacingALambdaParameterForwardsTheDisplacedStateAndGuardsTheReplacement(bool refill)
    {
        var parameter = f.Local("item", f.Optional(f.Shared));
        var replace = refill ? new ReplaceExpression(HandBuiltModel.Node(), Ref(parameter), Made(f.Shared), parameter.Type) : Emptied(Ref(parameter));
        var emitted = EmitLambda(parameter, Run(f.Call(Take(), replace)));

        Assert.Matches(@"Take\(.*\.Argument\(0, .*MistConstruction\.Replace\(.*Locate\(ref item, ref (?<state>\w+)\)\)[\s\S]*finally[\s\S]*if \(\k<state>\) \{ item\?\.Drop\(\);", emitted);
        Assert.DoesNotMatch(@"Replace\(.*Locate\(ref item, ref \w+\)\)\.Value", emitted);
    }

    [Fact]
    public void AnExpressionLambdaReleasesTheReplacementAfterAnExplicitHandoff()
    {
        var type = f.Optional(f.Shared);
        var parameter = f.Local("item", type);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Ref(parameter), Made(f.Shared), type);
        var emitted = EmitLambda(parameter, Emptied(Slot(false, type)()), f.Call(Take(), replace), null);

        Assert.Matches(@"Take\(.*Replace[\s\S]*finally[\s\S]*item\?\.Drop\(\);", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnwrittenLambdaParameterReleasesWhatACallHandsIt(bool expression)
    {
        var type = f.Optional(f.Shared);
        var parameter = f.Local("item", type);
        var read = Slot(false, type);
        var ignored = f.Call(Take(), read());
        var emitted = EmitLambda(parameter, Emptied(read()), expression ? ignored : null, expression ? null : HandBuiltModel.Block(Run(ignored)));

        Assert.Matches(@"var (?<state>\S+) = \S+\.HasArgument\(0, item\);[\s\S]*Take\([\s\S]*finally[\s\S]*if \(\k<state>\) \{ item\?\.Drop\(\);", emitted);
    }

    [Fact]
    public void ALambdaOutsideAnyBodyReleasesAParameterItsBlockIgnores()
    {
        var parameter = f.Local("item", f.Optional(f.Shared));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [parameter], null, HandBuiltModel.Block(), false, new FunctionType([parameter.Type], f.Void));
        var writer = new CSharpWriter();

        BodyEmitter.EmitExpression(lambda, writer, new DiagnosticBag());

        Assert.Matches(@"finally[\s\S]*item\?\.Drop\(\);", writer.ToString());
    }

    [Fact]
    public void ADelegateCallTakesTheValueHeldWhileALaterArgumentIsMade()
    {
        var type = f.Optional(f.Shared);
        var action = f.Local("action", new FunctionType([type, type], f.Void));
        var invoke = new InvocationExpression(HandBuiltModel.Node(), Ref(action), [Made(f.Shared), Made(f.Shared)], f.Void, null, [type, type]);
        var caller = Hosted(Declare(action, HandBuiltModel.Literal(action.Type, null)), Run(f.Call(Take(), Slot(false, type)())), Run(invoke));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        Assert.Matches(@"Invoke<.*Taken\(\w+ = new .*Shared\(\), ref (?<held>\w+)\).*Handed<.*>\(\w+\.Argument\(1, .*, ref \k<held>\)", EmittedMethod(caller));
    }

    private string EmitLambda(LocalVariable parameter, params Statement[] body)
    {
        return EmitLambda(parameter, Slot(false, parameter.Type)(), null, HandBuiltModel.Block(body));
    }

    private string EmitLambda(LocalVariable parameter, Expression argument, Expression? result, Block? body)
    {
        var type = parameter.Type;
        var function = new FunctionType([type], f.Void);
        var action = f.Local("action", function);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [parameter], result, body, false, function);
        var invoke = new InvocationExpression(HandBuiltModel.Node(), Ref(action), [argument], f.Void, null, [type]);
        var caller = Hosted(Declare(action, lambda), Run(invoke));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        return EmittedMethod(caller);
    }

    [Fact]
    public void AnOpenParameterWithoutConstructionStateRecordsTheClosedReference()
    {
        var open = new TypeParameter("T", 0, new Scope(f.Sink.Scope), null);
        var method = new Method("Forward", f.Void, [new Parameter("value", open)], default)
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        method.TypeParametersList.Add(open);
        f.Sink.MethodsList.Add(method);
        var caller = Calling(Ref(f.Local("sink", f.Sink)), method, f.Optional(f.Shared));
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var emitted = EmittedMethod(caller);

        Assert.Matches(@"Forward.*PassToClr\(.*Read<.*>\(box\.Kept, false\)", emitted);
    }

    [Fact]
    public void AnIntrinsicMemberRecordsTheAliasForLaterClrCallbacks()
    {
        var list = new ClassType("List", "Standard", new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Standard", MistAssemblyKind.Standard),
            Modifiers = new MemberModifiers { IsIntrinsic = true },
        };
        var add = new Method("Add", f.Void, [new Parameter("item", f.Plain)], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = list };
        var caller = Calling(Ref(f.Local("items", list)), add, f.Optional(f.Shared));
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var emitted = EmittedMethod(caller);

        Assert.Matches(@"items\.Add\(MistConstruction\.PassToClr\(MistConstruction\.Read<.*>\(box\.Kept, false\)\)\.Value\)", emitted);
    }

    [Fact]
    public void AnAmbientIndexerReadsTheStateRecordedByTheCollectionCall()
    {
        var type = f.Optional(f.Shared);
        var collection = new ClassType("Collection", "Native", new Scope(null), null, null) { Assembly = MistAssembly.Ambient };
        var items = f.Local("items", collection);
        var add = new Method("Add", f.Void, [new Parameter("item", type)], default) { DeclaringType = collection };
        var element = new IndexExpression(HandBuiltModel.Node(), Ref(items), HandBuiltModel.Literal(f.Int32, 0), type)
        {
            Indexer = new Indexer(type, [new Parameter("index", f.Int32)], default) { DeclaringType = collection },
        };
        var caller = Hosted(Run(Invoke(Ref(items), add, Slot(false, type)(), type)), Run(f.Call(Take(), element)));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var emitted = EmittedMethod(caller);

        Assert.Matches(@"items\.Add\(.*PassToClr\(.*Read<.*>\(box\.Kept, false\)", emitted);
        Assert.Matches(@"Take\(.*\.Argument\(0, MistConstruction.ReadFromClr<.*>\(items\[0\]\)", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReferenceReadBackFromACollectionChecksTheRecordedLoan(bool iteration)
    {
        var type = f.Optional(f.Shared);
        var array = new ConstructedType(f.Model.Type("Array<,>"), [type, new UnknownValueType(f.Int32)]);
        var items = f.Local("items", array);
        var literal = new ArrayLiteralExpression(HandBuiltModel.Node(), type, [Slot(false, type)()], array);
        Expression element = iteration
            ? Ref(new LocalVariable("item", type) { IsIterationVariable = true })
            : new IndexExpression(HandBuiltModel.Node(), Ref(items), HandBuiltModel.Literal(f.Int32, 0), type);
        var caller = Hosted(Declare(items, literal), Run(f.Call(Take(), element)));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        var emitted = EmittedMethod(caller);

        Assert.Matches(@"PassToClr\(.*Read<.*>\(box\.Kept, false\)", emitted);
        Assert.Matches(@"Take\(.*\.Argument\(0, MistConstruction.ReadFromClr<", emitted);
    }

    [Fact]
    public void AMistParameterReachedFromClrCodeAsksByReference()
    {
        _ = Emit(Take(), Slot(property: false, f.Optional(f.Shared))(), out var callee);
        var runtime = new CSharpWriter();
        ConstructionLowering.Emit(runtime);

        Assert.Contains("Take(MistConstruction.Receive(), value)", callee, StringComparison.Ordinal);
        Assert.Contains("HasArgument(0, value)", callee, StringComparison.Ordinal);
        Assert.Contains("caller is not Caller.Clr || TakesFromClr(value)", runtime.ToString(), StringComparison.Ordinal);
    }

    private LocalReferenceExpression Native(bool isClass, out Method method)
    {
        MemberType contract = isClass
            ? new ClassType("Consumer", "Native", new Scope(null), null, null) { Assembly = new MistAssembly("Native", MistAssemblyKind.Ambient) }
            : new AbstractType("IConsumer", "Native", new Scope(null), null, null) { Assembly = new MistAssembly("Native", MistAssemblyKind.Ambient) };
        method = new Method("Consume", f.Void, [new Parameter("value", f.Plain)], new MemberModifiers { IsClrProjected = true })
        {
            DeclaringType = contract,
        };
        return Ref(f.Local("sink", contract));
    }

    private static InvocationExpression Invoke(Expression receiver, Method method, Expression passed, IMistType closed, bool conditional = false)
    {
        var node = HandBuiltModel.Node();
        var access = new MemberAccessExpression(node, receiver, method.Name, method.ReturnType, isConditional: conditional);
        return new InvocationExpression(node, access, [passed], method.ReturnType, method, [closed]);
    }

    private Method Calling(Expression receiver, Method method, IMistType closed, bool conditional = false)
    {
        var caller = Hosted(Run(Invoke(receiver, method, Slot(false, closed)(), closed, conditional)));
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        return caller;
    }

    [Fact]
    public void AParameterThatMayHoldAnAliasReleasesOnlyWhatItWasGiven()
    {
        var take = Take();
        var read = Slot(property: false, f.Optional(f.Shared));

        _ = Emit(take, read(), out var callee);

        Assert.Matches(@"var (?<state>\S+) = ǀconstructionCall\.HasArgument\(0, value\);[\s\S]*if \(\k<state>\) \{ value\?\.Drop\(\); \}", callee);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADisplacedValueIsHeldUntilTheCallIsEntered(bool property)
    {
        var read = Slot(property, f.Optional(f.Shared));
        var take = Take(new Parameter("count", f.Int32));
        var result = new ResultModel();
        var attempt = new Method("Attempt", result.Result(f.Int32, result.Text), [], new MemberModifiers { IsStatic = true });
        var later = result.Propagate(f.Call(attempt), attempt.ReturnType);

        var emitted = Emit(take, Emptied(read()), out _, [later]);

        Assert.Equal(2, emitted.Split("Replace", StringSplitOptions.None).Length);
        Assert.Matches(@"Replace[^\n]*\n[\s\S]*Attempt\(\)[\s\S]*Take\([\s\S]*finally[\s\S]*\.Drop\(\);", emitted);
    }

    [Theory]
    [InlineData(Accessibility.Public, "internal")]
    [InlineData(Accessibility.Private, "private")]
    [InlineData(Accessibility.Protected, "private protected")]
    public void AReplacedPropertyIsStoredInAFieldTheReplaceCanReach(Accessibility accessibility, string modifier)
    {
        var read = Slot(property: true, f.Int32, accessibility);
        var property = Assert.Single(f.Holder.PropertiesList);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), read(), HandBuiltModel.Literal(f.Int32, 9), f.Int32);
        _ = Hosted(Run(replace));
        f.AddSourceTypes(f.Holder, f.Sink);

        Assert.Null(BackingStorage.DeclaredField(property));
        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        var storage = BackingStorage.DeclaredField(property);
        var writer = new CSharpWriter();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, new DiagnosticBag());

        Assert.NotNull(storage);
        Assert.Contains($"{modifier} int {storage}", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal($"MistExchange.Replace<int>(9, ref box.{storage});", Emitted(HandBuiltModel.Block(Run(replace))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiscardedReplaceInAnUntrackedStructEndsTheDisplacedValue(bool property)
    {
        var holder = HandBuiltModel.Struct("Loose");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var packed = f.RelevantStruct("Packed");
        var type = f.Optional(packed);
        var local = new LocalVariable("box", holder);
        var replace = new ReplaceExpression(HandBuiltModel.Node(), Read(holder, local, property, type, Accessibility.Public)(), Made(packed), type);
        _ = Hosted(Run(replace));
        f.AddSourceTypes(holder, packed, f.Sink);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.EndAtStatement(replace);

        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        using var construction = ConstructionLowering.Enter();
        using var lifetime = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(replace)));

        Assert.Equal(2, emitted.Split("MistExchange.Replace<", StringSplitOptions.None).Length);
        Assert.Matches(@"^MistConstruction\.Release\(.*Drop\(", emitted);
    }

    private static ReplaceExpression Emptied(Expression slot)
    {
        return new ReplaceExpression(HandBuiltModel.Node(), slot, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, slot.Type), slot.Type);
    }

    private Method Take(params Parameter[] later)
    {
        return TakeValue(f.Optional(f.Shared), later);
    }

    private Method TakeValue(IMistType type, params Parameter[] later)
    {
        var take = new Method("Take", f.Void, [new Parameter("value", type), .. later], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
            DeclarationNode = HandBuiltModel.Node(),
        };
        f.Sink.MethodsList.Add(take);
        return take;
    }

    private Func<MemberAccessExpression> Slot(bool property, IMistType type, Accessibility accessibility = Accessibility.Public)
    {
        return Read(f.Holder, box, property, type, accessibility);
    }

    private static Func<MemberAccessExpression> Read(ConcreteType holder, LocalVariable local, bool property, IMistType type, Accessibility accessibility)
    {
        if(property)
        {
            var kept = new Property("Kept", type, new MemberModifiers { Accessibility = accessibility })
            {
                DeclaringType = holder,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            };
            holder.PropertiesList.Add(kept);
            return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), kept.Name, type, member: new PropertyResult(kept, holder, []));
        }

        var field = new Field("Kept", type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = accessibility }) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        return () => new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), field.Name, type, member: new FieldResult(field, holder, []));
    }

    private Method Hosted(params Statement[] statements)
    {
        var caller = f.Function("Caller", HandBuiltModel.Block(statements));
        f.Sink.MethodsList.Add(caller);
        return caller;
    }

    private string Emit(Method take, Expression passed, params Statement[] others)
    {
        return Emit(take, passed, out _, [], others);
    }

    private string Emit(Method take, Expression passed, out string callee, Expression[]? later = null, Statement[]? others = null)
    {
        var caller = Hosted([Run(f.Call(take, [passed, .. later ?? []])), .. others ?? []]);
        f.AddSourceTypes(f.Holder, f.Shared, f.Sink);
        using var replaced = ReplacedProperties.Enter(f.Model.Model);
        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = new CSharpWriter();
        MethodEmitter.Emit(take, emitReadonly: false, body, new DiagnosticBag());
        callee = body.ToString();
        return EmittedMethod(caller);
    }
}