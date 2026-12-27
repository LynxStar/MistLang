using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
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
public sealed class ReplacementLifetimeTransferEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnUnconstrainedStaticStoreUsesTheClosedTypesTrackedRelease(bool witnessed)
    {
        var value = Relevant("Counted", withDrop: true);
        var owner = HandBuiltModel.Class("Generic`1");
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        var field = new Field("Slot", parameter, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        f.AddSourceTypes(owner, value);
        _ = f.Model.Interner.GetOrCreateConstructedType(owner, [value]);
        var node = HandBuiltModel.Node();
        var next = new Parameter("next", parameter);
        var assignment = new AssignmentExpression(node, new FieldReferenceExpression(node, field), Ref(next), parameter);
        var method = new Method("Put", f.Void, [next], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(Run(assignment)),
        };
        owner.MethodsList.Add(method);

        using var construction = ConstructionLowering.Enter();
        using var lifetime = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        using var witness = witnessed ? ClosingWitnesses.Enter([parameter]) : null;
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(method, emitReadonly: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.True(ConstructionLowering.NeedsTrackedRelease);
        Assert.Contains("MistConstruction.ReleaseTracked", writer.ToString());
        var passed = witnessed ? "__closing_T, next" : "next";
        Assert.Contains($"=> Put(MistConstruction.Receive(), {passed});", writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedGenericUnionStoreReleasesThroughTheClosedCarrier(bool plannedInOpenBody)
    {
        var value = Relevant("Counted", withDrop: true);
        var parameter = new TypeParameter("T", 0, f.Box.Scope, f.Box);
        var type = new UnionType([parameter, f.Int32]);
        var field = new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
        var node = HandBuiltModel.Node();
        var assignment = new AssignmentExpression(node, new FieldReferenceExpression(node, field), HandBuiltModel.Literal(f.Int32, 0), type);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        if(plannedInOpenBody)
        {
            plan.Replace(assignment, null, Holding.Owned);
        }

        using var active = LifetimeLowering.Enter(plan);
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.Empty.With(parameter, value));
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref Box.Slot, ref Box.ǀconstructed_Slot)", emitted);
        Assert.Matches(@"static \((__e\d+), _\) => \{ \1\.Drop\(\); \}", emitted);
    }

    [Theory]
    [InlineData("block")]
    [InlineData("expression")]
    [InlineData("promoted")]
    public void AComputedGetterAndItsCallerShareTheReturnedConstructionState(string form)
    {
        var value = Relevant("Counted", withDrop: true);
        var node = HandBuiltModel.Node();
        var slot = new FieldReferenceExpression(node, StaticSlot(value));
        var exchange = new ReplaceExpression(node, slot, new DefaultExpression(node, value), value);
        var property = new Property("Take", value, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Box,
            Getter = form switch
            {
                "expression" => new PropertyAccessor { ExpressionBody = exchange },
                "promoted" => new PropertyAccessor { Body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Return(exchange)) },
                _ => new PropertyAccessor { Body = HandBuiltModel.Block(Return(exchange)) },
            },
        };
        f.Box.PropertiesList.Add(property);
        f.AddSourceTypes(f.Box);
        var read = new MemberAccessExpression(node, new TypeReferenceExpression(node, f.Box), property.Name, value,
            member: new PropertyResult(property, f.Box, []));
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var construction = ConstructionLowering.Enter();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var lifetime = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);
        var body = Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), read)));

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("return MistConstruction.Return(ǀconstructionCall, MistConstruction.Replace(", writer.ToString());
        if(form == "promoted")
        {
            Assert.Contains("MistConstruction.Track(MistConstruction.Begin(out var ǀconstructionCall), __Get_Take_0(ǀconstructionCall))", writer.ToString());
            Assert.Matches(@"MistConstruction\.Store\(await MistConstruction\.Await\((?:Probe\.)?Box\.__Get_Take_0\(\)\), out", body);
        }
        else
        {
            Assert.Contains("using var ǀgetter = new MistConstruction.GetterReturn(\"Take\");", writer.ToString());
            Assert.Matches(@"MistConstruction\.Store\(MistConstruction\.GetterResult<Probe.Counted>\(MistConstruction\.BeforeGetter\(\), (?:Probe\.)?Box\.Take, ""Take""\), out", body);
        }
    }

    [Fact]
    public void AnIndexerPublishesTheStateReturnedByAnExchange()
    {
        var value = Relevant("Counted", withDrop: true);
        var node = HandBuiltModel.Node();
        var slot = new FieldReferenceExpression(node, StaticSlot(value));
        var exchange = new ReplaceExpression(node, slot, new DefaultExpression(node, value), value);
        var indexer = new Indexer(value, [new Parameter("index", f.Int32)], default)
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(exchange)) },
        };
        f.Box.IndexersList.Add(indexer);
        f.AddSourceTypes(f.Box);
        var receiver = f.Local("box", f.Box);
        var read = new IndexExpression(node, Ref(receiver), HandBuiltModel.Literal(f.Int32, 0), value)
        {
            Indexer = indexer,
            ParameterType = f.Int32,
        };
        using var active = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        IndexerEmitter.Emit(indexer, emitReadonly: false, readonlyGetter: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.GetterReturn(\"[]\")", writer.ToString());
        Assert.Contains("return MistConstruction.Return(ǀconstructionCall, MistConstruction.Replace(", writer.ToString());
        Assert.Contains("MistConstruction.GetterResult<Probe.Counted>(MistConstruction.BeforeGetter(), box[0], \"[]\")",
            Emitted(HandBuiltModel.Block(Declare(f.Local("result", value), read))));
    }

    [Fact]
    public void AnAutoPropertyWritesAndReadsConstructionStateWithItsPayload()
    {
        var value = Relevant("Counted", withDrop: true);
        var node = HandBuiltModel.Node();
        var property = new Property("Slot", value, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Box,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        f.Box.PropertiesList.Add(property);
        f.AddSourceTypes(f.Box);
        var target = new MemberAccessExpression(node, new TypeReferenceExpression(node, f.Box), property.Name, value,
            member: new PropertyResult(property, f.Box, []));
        var replacement = new ReplaceExpression(node, new FieldReferenceExpression(node, StaticSlot(value)), new DefaultExpression(node, value), value);
        var assignment = new AssignmentExpression(node, target, replacement, value);
        var body = Emitted(HandBuiltModel.Block(Run(assignment), Declare(f.Local("result", value), target)));

        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics);
        var declaration = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(".ǀstoreProperty_Slot = MistConstruction.Replace(", body);
        Assert.Contains("MistConstruction.GetterResult<Probe.Counted>(MistConstruction.BeforeGetter(), ", body);
        Assert.Contains("MistConstruction.Read(field, ǀconstructedProperty_Slot)", declaration);
        Assert.Contains("var ǀsetter = MistConstruction.EnterSetter(\"property.Slot\");", declaration);
        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref field, ref ǀconstructedProperty_Slot), (value, ǀsetter.HasArgument(0)), static", declaration);
        Assert.Contains(".Drop();", declaration);
    }

    [Fact]
    public void AStructGetterAndItsCallerShareTheReceiversFieldState()
    {
        var value = Relevant("Counted", withDrop: true);
        var holder = Relevant("Holder");
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var node = HandBuiltModel.Node();
        var property = new Property("Take", value, default)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor
            {
                Body = HandBuiltModel.Block(Return(new FieldReferenceExpression(node, field))),
            },
        };
        holder.PropertiesList.Add(property);
        f.AddSourceTypes(holder);
        var local = f.Local("holder", holder);
        var read = new MemberAccessExpression(node, Ref(local), property.Name, value, member: new PropertyResult(property, holder, []));
        var body = Emitted(HandBuiltModel.Block(Declare(local, new DefaultExpression(node, holder)), Declare(f.Local("result", value), read)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var active = LifetimeLowering.Enter(new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>()));
        PropertyEmitter.Emit(property, emitReadonly: false, readonlyGetter: false, writer, diagnostics, self: holder);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.BeforeGetter(\"Take\", MistConstruction.State.Share(ref ", body);
        Assert.Contains("var ǀaccessorReceiver = ǀconstructionCall.Receiver;", writer.ToString());
        Assert.Contains("MistConstruction.State.Field(ref ǀaccessorReceiver,", writer.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyMappingPublishesConstructionStateUnderTheSlotName(bool structOwner)
    {
        var value = Relevant("Counted", withDrop: true);
        var node = HandBuiltModel.Node();
        ConcreteType owner = structOwner ? Relevant("Holder", withDrop: true) : f.Box;
        owner.FieldsList.Add(new Field("Stored", value, OwnershipKind.Unrestricted, default) { DeclaringType = owner });
        var contract = new AbstractType("ISource", "Probe", new Scope(null), null, null);
        var slot = new Property("Take", value, default) { DeclaringType = contract, Getter = new() };
        var source = new Property("Obtain", value, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { ExpressionBody = new DefaultExpression(node, value) },
        };
        var mapping = new PropertyMapping(source, slot, contract);
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, contract, "Probe", [mapping], [], node));
        f.AddSourceTypes(owner, contract);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var emitted = false;

        ConformanceEmitter.Emit(owner, writer, diagnostics, ref emitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.GetterReturn(\"Take\")", writer.ToString());
        var receiver = structOwner ? "\"Obtain\", ǀgetter.Call.Receiver" : "";
        Assert.Contains($"MistConstruction.GetterResult<Probe.Counted>(MistConstruction.BeforeGetter({receiver}), this.Obtain, \"Obtain\")", writer.ToString());
    }

    [Fact]
    public void SuspendedAssignmentReacquiresTheLocationAfterTheTaskCompletes()
    {
        var value = Relevant("Counted", withDrop: true);
        var pending = TaskLocal(value);
        var slot = StaticSlot(value);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), slot), Await(pending, value), value);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        using var active = LifetimeLowering.Enter(plan);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Contains("IsNullRef(in Box.Slot) is var", emitted);
        Assert.Contains("MistConstruction.TakeInto(await MistConstruction.Await(pending), MistConstruction.Locate(ref Box.Slot", emitted);
    }

    [Fact]
    public void StoringTheResultOfAnAwaitReadsTheTaskConstructionState()
    {
        var value = Relevant("Counted", withDrop: true);
        var pending = TaskLocal(value);
        var local = f.Local("result", value);

        var emitted = Emitted(HandBuiltModel.Block(Declare(local, Await(pending, value))));

        Assert.Contains("MistConstruction.Store(await MistConstruction.Await(pending), out", emitted);
    }

    [Fact]
    public void AnExpressionLambdaAndItsCallerShareTheConstructionCall()
    {
        var value = Relevant("Counted", withDrop: true);
        var type = f.Model.Interner.GetOrCreateFunctionType([], value);
        var read = f.Local("read", type);
        var slot = new FieldReferenceExpression(HandBuiltModel.Node(), StaticSlot(value));
        var exchange = new ReplaceExpression(HandBuiltModel.Node(), slot, new DefaultExpression(HandBuiltModel.Node(), value), value);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], exchange, null, false, type);
        var call = new InvocationExpression(HandBuiltModel.Node(), Ref(read), [], value, null, []);
        var emitted = Emitted(HandBuiltModel.Block(Declare(read, lambda), Declare(f.Local("result", value), call)));

        Assert.Contains("MistConstruction.Remember<System.Func<Probe.Counted>>", emitted);
        Assert.Contains("MistConstruction.Receive()", emitted);
        Assert.Contains("MistConstruction.Replace(", emitted);
        Assert.Contains("return MistConstruction.Return(", emitted);
        Assert.Contains("MistConstruction.Invoke<System.Func<Probe.Counted>, int, Probe.Counted>", emitted);
    }

    [Fact]
    public void AStructFieldSwapUsesTheSameFieldStateAsSynthesizedDrop()
    {
        var value = Relevant("Counted", withDrop: true);
        var holder = Relevant("Holder");
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var local = f.Local("holder", holder);
        var child = new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), field.Name, value,
            member: new FieldResult(field, holder, []));
        var slot = new FieldReferenceExpression(HandBuiltModel.Node(), StaticSlot(value));
        var swap = new SwapExpression(HandBuiltModel.Node(), slot, child, f.Void);
        var body = Emitted(HandBuiltModel.Block(Declare(local, new DefaultExpression(HandBuiltModel.Node(), holder)), Run(swap)));
        var writer = new CSharpWriter();
        var emittedDrop = false;
        DropEmitter.Emit(holder, writer, ref emittedDrop);

        Assert.Contains("MistConstruction.Swap(MistConstruction.Locate(ref Box.Slot", body);
        Assert.Contains("MistConstruction.Project<Probe.Holder, Probe.Counted>(MistConstruction.Locate(ref holder", body);
        var key = ConstructionLowering.FieldKey(field);
        Assert.Contains(key, body);
        Assert.Contains($"if (ǀconstruction.Field({key}))", writer.ToString());
    }

    [Fact]
    public void AStructMethodReceivesTheStateOfItsReceiverStorage()
    {
        var value = Relevant("Counted", withDrop: true);
        var holder = Relevant("Holder");
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        var drop = new Method("Drop", f.Void, [], default) { DeclaringType = holder, Body = HandBuiltModel.Block() };
        holder.MethodsList.Add(drop);
        var local = f.Local("holder", holder);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), drop.Name, f.Void);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Void, drop, []);
        var emitted = Emitted(HandBuiltModel.Block(Declare(local, new DefaultExpression(HandBuiltModel.Node(), holder)), Run(call)));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(drop, emitReadonly: false, writer, diagnostics, holder);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains(".WithReceiver(MistConstruction.State.Share(ref ", emitted);
        var method = writer.ToString();
        Assert.Contains("ǀconstruction_Drop(MistConstruction.State state)", method);
        Assert.Contains(".Receiver;", method);
        Assert.Contains($".Field({ConstructionLowering.FieldKey(field)})) {{ this.Child.Drop(); }}", method);
    }

    [Fact]
    public void ADelegatingConstructorKeepsTheStateBuiltByItsInitializer()
    {
        var value = Relevant("Counted", withDrop: true);
        var holder = Relevant("Holder");
        holder.FieldsList.Add(new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        var inner = new Constructor(holder.Name, holder, [new Parameter("child", value, default)], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(),
        };
        var outer = new Constructor(holder.Name, holder, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(),
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = inner,
            ChainParameterTypes = [value],
        };
        outer.ChainArgumentsList.Add(new DefaultExpression(HandBuiltModel.Node(), value));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        ConstructorEmitter.Emit(outer, holder, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains(": this(ǀconstructionCall.Chain(), ǀconstructionCall.Chained.Argument(0", emitted);
        Assert.Contains("= ǀconstructionCall.Chained.ReturnConstructed;", emitted);
        Assert.Contains("ǀconstructionCall.Returned(", emitted);
    }

    [Fact]
    public void CoalescingAssignmentReleasesTheValueAtStoreTimeOnlyInTheAbsentBranch()
    {
        var value = Relevant("Counted", withDrop: true);
        var optional = f.Optional(value);
        var slot = new FieldReferenceExpression(HandBuiltModel.Node(),
            new Field("Slot", optional, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box });
        var exchanged = new FieldReferenceExpression(HandBuiltModel.Node(), StaticSlot(value));
        var source = new ReplaceExpression(HandBuiltModel.Node(), exchanged, Ref(f.Local("next", value)), value);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), slot, source, value, isCoalescing: true);
        var emitted = Emitted(HandBuiltModel.Block(Run(assignment))).ReplaceLineEndings("\n");

        Assert.Matches(@"var (__e\d+) = MistConstruction\.Locate\(ref Box\.Slot, ref Box\.ǀconstructed_Slot\);\n"
            + @"\s*if \(\1\.Value is null\)\n\s*\{\n"
            + @"\s*var (__e\d+) = .*MistConstruction\.Replace\(.*\n"
            + @"\s*_ = MistConstruction\.TakeInto\(\2, \1, static \(__e\d+, _\) => \{ .*\.Drop\(\);", emitted);
    }

    [Fact]
    public void CoalescingUnwrapsThePresentPayloadWithItsConstructionState()
    {
        var value = Relevant("Counted", withDrop: true);
        var optional = f.Optional(value);
        var left = f.Local("maybe", optional);
        var absent = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var choice = new CoalesceExpression(HandBuiltModel.Node(), Ref(left), Ref(f.Local("fallback", value)), value);
        var emitted = Emitted(HandBuiltModel.Block(Declare(left, absent), Declare(f.Local("result", value), choice)));

        Assert.Matches(@"MistConstruction\.Read<Probe\.Counted\?>\(maybe, ǀconstructed___e\d+\) is \(\{ \} (__e\d+), var (__e\d+)\)"
            + @" \? MistConstruction\.Read<Probe\.Counted>\(\1, \2\) : MistConstruction\.Read<Probe\.Counted>\(fallback, true\)", emitted);
    }

    [Fact]
    public void AStructConstructorStoresTheInitializerStateBeforeItsBody()
    {
        var value = Relevant("Counted", withDrop: true);
        var holder = Relevant("Holder");
        var slot = new FieldReferenceExpression(HandBuiltModel.Node(), StaticSlot(value));
        var initial = new ReplaceExpression(HandBuiltModel.Node(), slot, new DefaultExpression(HandBuiltModel.Node(), value), value);
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = holder, Initializer = initial };
        holder.FieldsList.Add(field);
        var constructor = new Constructor(holder.Name, holder, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(),
        };
        holder.ConstructorsList.Add(constructor);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(constructor, holder, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var key = ConstructionLowering.FieldKey(field);
        Assert.Matches(@"MistConstruction\.State (__e\d+) = MistConstruction\.State\.NewValue\(\);", emitted);
        Assert.Matches(@"this\.Child = MistConstruction\.Store\(MistConstruction\.Replace\([^\r\n]*"
            + $@"out MistConstruction\.State\.Field\(ref (__e\d+), {Regex.Escape(key)}\)\);", emitted);
        Assert.DoesNotContain($"{key}) = true", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyClassFieldUsesDirectConstructorAccess(bool explicitReceiver)
    {
        var value = Relevant("Counted", withDrop: true);
        var field = new Field("Child", value, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = f.Box };
        var node = HandBuiltModel.Node();
        Expression target = explicitReceiver
            ? new MemberAccessExpression(node, new ThisExpression(node, f.Box), field.Name, value, member: new FieldResult(field, f.Box, []))
            : new FieldReferenceExpression(node, field);
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, value), value);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var within = BodyEmitter.Within(f.Box);
        BodyEmitter.EmitExpression(assignment, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"MistConstruction.Locate(ref this.Child, ref this.{ConstructionLowering.FieldName(field)})", writer.ToString());
    }

    [Fact]
    public void ConditionalTrackedAssignmentRegistersItsExchangeHelper()
    {
        var value = Relevant("Counted", withDrop: true);
        var optional = f.Optional(value);
        var node = HandBuiltModel.Node();
        var field = new Field("Child", optional, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var target = new MemberAccessExpression(node, Ref(f.Local("holder", f.Optional(f.Box))), field.Name, optional,
            isConditional: true, member: new FieldResult(field, f.Box, []))
        { BoundReceiverType = f.Box };
        var assignment = new AssignmentExpression(node, target, new DefaultExpression(node, optional), optional);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.Replace(assignment, null, Holding.Owned);

        ExchangeLowering.Reset();
        try
        {
            using var active = LifetimeLowering.Enter(plan);
            var emitted = Emitted(HandBuiltModel.Block(Run(assignment)));

            Assert.Contains("MistExchange.Conditional<", emitted);
            Assert.Contains("MistConstruction.Assign(", emitted);
            Assert.True(ExchangeLowering.Used());
        }
        finally
        {
            ExchangeLowering.Reset();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericFieldDeclarationsAndClosedAssignmentsShareConstructionState(bool isStatic)
    {
        var value = Relevant("Counted", withDrop: true);
        var owner = HandBuiltModel.Class("Generic`1");
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        owner.TypeParametersList.Add(parameter);
        var field = new Field("Slot", parameter, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        f.AddSourceTypes(owner, value);
        var closing = f.Model.Interner.GetOrCreateConstructedType(owner, [value]);
        var node = HandBuiltModel.Node();
        Expression receiver = isStatic ? new TypeReferenceExpression(node, closing) : Ref(f.Local("owner", closing));
        var access = new MemberAccessExpression(node, receiver, field.Name, value, member: new FieldResult(field, owner, []));
        var assignment = new AssignmentExpression(node, access, new DefaultExpression(node, value), value);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        FieldEmitter.Emit(field, inReadonlyType: false, writer, diagnostics);
        var body = Emitted(HandBuiltModel.Block(Run(assignment)));

        Assert.Empty(diagnostics.ToImmutableArray());
        var flag = ConstructionLowering.FieldName(field);
        var declaration = writer.ToString();
        Assert.Contains($"ref MistConstruction.State {flag} => ref {flag}_state", declaration);
        Assert.Matches($@"Locate\(ref ([^,]+)\.Slot, ref \1\.{Regex.Escape(flag)}\)", body);
        if(!isStatic)
        {
            Assert.Contains($"(T, MistConstruction.State) {flag}ǀinit", declaration);
            Assert.Contains("MistOwnership.Released(", declaration);
            Assert.Contains($"if (this.{flag}) {{ MistOwnership.Released(this.Slot, this.{flag}); }}", DropInsertion.FieldDrop(field));
        }
    }

    [Fact]
    public void AConditionalFieldReadBranchesBeforeReadingPayloadAndConstructionState()
    {
        var value = Relevant("Counted", withDrop: true);
        var optional = f.Optional(value);
        var node = HandBuiltModel.Node();
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var receiver = Ref(f.Local("holder", f.Optional(f.Box)));
        var access = new MemberAccessExpression(node, receiver, field.Name, optional, isConditional: true, member: new FieldResult(field, f.Box, []))
        { BoundReceiverType = f.Box };

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("result", optional), access)));

        var flag = Regex.Escape(ConstructionLowering.FieldName(field));
        Assert.Matches($@"holder is \{{ \}} (__e\d+) \? MistConstruction\.Read<Probe\.Counted\?>\(\1\.Child, \1\.{flag}\) : default", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAbstractCallPassesConstructionStateAcrossDispatch(bool byRef)
    {
        var value = Relevant("Counted", withDrop: true);
        var scope = new Scope(null);
        var contract = new AbstractType("ISource", "Probe", scope, null, null);
        var direction = byRef ? ByRefDirection.Ref : ByRefDirection.None;
        var parameter = new Parameter("item", value, new ParameterModifier(IsReadonly: false, IsRef: byRef, OwnershipKind.Unrestricted, direction));
        var method = new Method("Pull", value, [parameter], default) { DeclaringType = contract };
        contract.MethodsList.Add(method);
        f.AddSourceTypes(value, contract);
        var node = HandBuiltModel.Node();
        var receiver = Ref(f.Local("source", contract));
        var callee = new MemberAccessExpression(node, receiver, method.Name, value);
        var item = f.Local("item", value);
        var call = new InvocationExpression(node, callee, [Ref(item)], value, method, [value]) { WrittenRef = [byRef] };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        using var construction = ConstructionLowering.Enter();
        TypeEmitter.EmitInterfaceMethod(method, writer, diagnostics);
        var body = Emitted(HandBuiltModel.Block(
            Declare(item, new DefaultExpression(node, value)), Declare(f.Local("result", value), call)));

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Pull(MistConstruction.Call ǀconstructionCall,", writer.ToString());
        Assert.Contains("new MistConstruction.DispatchScope(ǀconstructionCall.WithBoxedReceiver(this))", writer.ToString());
        Assert.Contains("MistConstruction.Result(MistConstruction.Begin(", body);
        if(byRef)
        {
            Assert.Contains("ǀconstructionCall.Link(0, ref ǀconstruction_item);", writer.ToString());
            Assert.Contains(", ref item, ref ǀconstructed_", body);
        }
        else
        {
            Assert.Contains(".Argument(0, MistConstruction.Read<Probe.Counted>(item,", body);
        }
    }

    [Fact]
    public void AClassFieldPairsItsDeclarationInitializerWithTheStateUsedByDrop()
    {
        var value = Relevant("Counted", withDrop: true);
        var node = HandBuiltModel.Node();
        var source = new FieldReferenceExpression(node, StaticSlot(value));
        var initial = new ReplaceExpression(node, source, new DefaultExpression(node, value), value);
        var field = new Field("Child", value, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box, Initializer = initial };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, inReadonlyType: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var flag = ConstructionLowering.FieldName(field);
        Assert.Matches(@"Child = MistConstruction\.StageInitializer<Probe\.Counted>\(MistConstruction\.Replace\([^\r\n]*;\n"
            + $@"private MistConstruction\.State {flag}_state = MistConstruction\.TakeInitializerState\(\);",
            writer.ToString().ReplaceLineEndings("\n"));
        Assert.Contains($"if (this.{flag})", DropInsertion.FieldDrop(field));
    }

    [Fact]
    public void AClassFieldObjectInitializerUsesTheSameLocationAsAssignment()
    {
        var value = Relevant("Counted", withDrop: true);
        var optional = f.Optional(value);
        var node = HandBuiltModel.Node();
        var field = new Field("Child", optional, OwnershipKind.Unrestricted, default) { DeclaringType = f.Box };
        var initial = new DefaultExpression(node, optional);
        var entry = new ObjectInitializerAssignment(node, field.Name, initial, optional, member: new FieldResult(field, f.Box, []));
        var creation = new NewExpression(node, f.Box, [], null, [entry], []);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        FieldEmitter.Emit(field, inReadonlyType: false, writer, diagnostics);
        BodyEmitter.EmitExpression(creation, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var flag = ConstructionLowering.FieldName(field);
        var emitted = writer.ToString();
        Assert.Contains($"{flag}ǀinit = MistConstruction.Read<Probe.Counted?>(", emitted);
        Assert.Contains($"MistConstruction.Assign(MistConstruction.Locate(ref this.Child, ref this.{flag}), value, static", emitted);
    }

    [Fact]
    public void AnAwaitedCompoundStoreUpdatesTheStateOfTheCapturedArrayElement()
    {
        var resource = Relevant("Counted", withDrop: true);
        var field = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [resource]);
        var pending = TaskLocal(f.Int32);
        var node = HandBuiltModel.Node();
        var index = new IndexExpression(node, Ref(f.Local("items", array)), f.Call(f.Risky), resource);
        var target = new MemberAccessExpression(node, index, field.Name, field.Type, member: new FieldResult(field, resource, []));
        var compound = new CompoundAssignmentExpression(node, target, BinaryOperatorKind.Add, Await(pending, f.Int32), field.Type, null, IncrementForm.None);
        var emitted = Emitted(HandBuiltModel.Block(Run(compound)));

        Assert.Matches(@"MistArrayLocation\.Capture\(items, (?:Probe\.)?Sink\.Risky\(\)\) is var (__e\d+) \? MistConstruction\.State\.AfterContentsWrite"
            + @"\(\1\.Array\[\1\.Index\]\.Id \+= [^,]*await[^,]*, ref MistConstruction\.Project<[^>]+>\(MistConstruction\.Element\(\1\.Array, \1\.Index\)", emitted);
    }

    private LocalVariable TaskLocal(IMistType result)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        task.TypeParametersList.Add(new TypeParameter("T", 0, task.Scope, task));
        return f.Local("pending", new ConstructedType(task, [result]));
    }

    private static InvocationExpression Await(LocalVariable pending, IMistType result)
    {
        var task = ((ConstructedType)pending.Type).Definition;
        var drop = new Method("Drop", result, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = (ConcreteType)task };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(pending), drop.Name, result);
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [], result, drop, []);
    }

    private Field StaticSlot(StructType type)
    {
        return new Field("Slot", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Box };
    }

    private StructType Relevant(string name, bool withDrop = false)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        type.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        if(withDrop)
        {
            type.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = type });
        }

        return type;
    }
}