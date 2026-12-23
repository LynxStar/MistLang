using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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
public sealed class ReplacementLifetimeDispatchEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstrainedDispatchKeepsTheValueLocationAndTheReferenceTarget(bool byRef)
    {
        var (contract, _, _) = Types();
        var type = new TypeParameter("T", 0, f.Sink.Scope, declaringType: null);
        type.ConstraintsList.Add(new TypeConstraint(contract));
        var method = new Method("Replace", f.Int32, [], new MemberModifiers { IsRef = byRef }) { DeclaringType = contract };
        contract.MethodsList.Add(method);
        var call = Call(Ref(f.Local("holder", type)), method);
        var block = HandBuiltModel.Block(Declare(f.Local("next", f.Int32), call));
        f.Sink.MethodsList.Add(f.Function("ReplaceThroughConstraint", block));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitInterfaceMethod(method, writer, diagnostics);
        var definition = writer.ToString();
        var body = Emitted(block);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Probe.IHolder.ǀConstrained_Replace(ref holder, MistConstruction.CaptureReference(holder), true, MistConstruction.Begin(", body);
        Assert.Contains("where ǀSelf : Probe.IHolder", definition);
        Assert.Contains("ǀconstructionCall.WithReceiver(ǀreceiverState) : ǀconstructionCall.WithBoxedReceiver(ǀcaptured)", definition);
        var returning = byRef ? "return ref" : "return";
        Assert.Contains($"{returning} ((Probe.IHolder)ǀcaptured).Replace();", definition);
        Assert.Contains($"{returning} ǀreceiver.Replace();", definition);
    }

    [Fact]
    public void AnAbstractRefReturnCarriesStateIntoTheConcreteBodyAndForwardsTheAlias()
    {
        var (contract, holder, field) = Types();
        var modifiers = new MemberModifiers { IsRef = true };
        var slot = new Method("Replace", f.Int32, [], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var result = new Field("Result", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = holder };
        holder.FieldsList.Add(result);
        var set = new AssignmentExpression(HandBuiltModel.Node(), Ref(field), new DefaultExpression(HandBuiltModel.Node(), field.Type), field.Type);
        var replace = new Method("Replace", f.Int32, [], modifiers)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Run(set), new ReturnStatement(Ref(result), f.Int32, isRef: true)),
        };
        holder.MethodsList.Add(replace);

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitInterfaceMethod(slot, writer, diagnostics);
        MethodEmitter.Emit(replace, emitReadonly: false, writer, diagnostics, holder);
        var definition = writer.ToString();
        var call = Call(Ref(f.Local("holder", contract)), slot);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("return ref Replace();", definition);
        Assert.Contains("=> ref Replace(MistConstruction.Receive());", definition);
        Assert.Contains("MistConstruction.State.Field(ref ", definition);
        Assert.Contains("holder.Replace(MistConstruction.Begin(", Emitted(HandBuiltModel.Block(Run(call))));
    }

    [Fact]
    public void ARefReturningForwarderScopesItsHiddenStateButKeepsThePayloadAlias()
    {
        var (contract, holder, field) = Types();
        var input = new Parameter("input", field.Type, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var modifiers = new MemberModifiers { IsRef = true };
        var slot = new Method("Replace", f.Int32, [input], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var result = new Field("Result", f.Int32, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = holder };
        var replace = new Method("Replace", f.Int32, [input], modifiers)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ReturnStatement(Ref(result), f.Int32, isRef: true)),
        };
        holder.MethodsList.Add(replace);

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitInterfaceMethod(slot, writer, diagnostics);
        MethodEmitter.Emit(replace, emitReadonly: false, writer, diagnostics, holder);
        var definition = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("ref Probe.Counted input, scoped ref MistConstruction.State ǀconstruction_input", definition);
        Assert.Contains("ǀconstructionCall.Link(0, ref ǀconstruction_input);", definition);
        Assert.Contains("return ref Replace(ǀconstructionCall, ref input, ref ǀconstruction_input);", definition);
        Assert.Contains("return ref Probe.Holder.Result;", definition);
    }

    [Theory]
    [InlineData("plain", "ref ")]
    [InlineData("ref struct return", "scoped ref ")]
    [InlineData("ref struct receiver", "scoped ref ")]
    [InlineData("ref struct argument", "scoped ref ")]
    [InlineData("readonly ref struct argument", "ref ")]
    public void AHiddenStateIsScopedWhereARefStructCouldKeepIt(string shape, string passing)
    {
        var (_, holder, field) = Types();
        var view = new StructType("View", "Probe", null, null, null) { Modifiers = new MemberModifiers { IsRef = true } };
        var input = new Parameter("input", field.Type, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var isReadonly = shape == "readonly ref struct argument";
        var beside = new Parameter("view", view, new ParameterModifier
        {
            IsRef = true,
            IsReadonly = isReadonly,
            Direction = isReadonly ? ByRefDirection.In : ByRefDirection.Ref,
        });
        var method = new Method("Store", shape == "ref struct return" ? view : f.Int32,
            shape.EndsWith("argument", StringComparison.Ordinal) ? [input, beside] : [input], default)
        {
            DeclaringType = shape == "ref struct receiver" ? view : holder,
        };

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var emitted = ParameterEmitter.Emit(method.ParametersList, new DiagnosticBag(), method: method, trackConstruction: true);

        Assert.StartsWith($"ref Probe.Counted input, {passing}MistConstruction.State ǀconstruction_input", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReturnedRelevantReferenceSharesItsSlotsConstructionState(bool forwarded)
    {
        var (_, _, field) = Types();
        var resource = field.Type;
        var slot = new Field("Source", resource, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.FieldsList.Add(slot);
        var modifiers = new MemberModifiers { IsRef = true, IsStatic = true };
        var parameter = new Parameter("item", resource, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var identity = new Method("Identity", resource, [parameter], modifiers)
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(new ReturnStatement(Ref(parameter), resource, isRef: true)),
        };
        f.Sink.MethodsList.Add(identity);

        var returned = forwarded ? (Expression)f.Call(identity, Ref(slot)) : Ref(slot);
        var lend = new Method("Lend", resource, [], modifiers)
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(new ReturnStatement(returned, resource, isRef: true)),
        };
        f.Sink.MethodsList.Add(lend);
        var alias = new LocalVariable("result", resource) { IsRef = true };
        var caller = HandBuiltModel.Block(Declare(alias, f.Call(lend)),
            Run(Assign(alias, new DefaultExpression(HandBuiltModel.Node(), resource))));
        f.Sink.MethodsList.Add(f.Function("ReplaceThroughAlias", caller));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(identity, emitReadonly: false, writer, diagnostics);
        MethodEmitter.Emit(lend, emitReadonly: false, writer, diagnostics);
        var definitions = writer.ToString();
        var body = Emitted(caller);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("scoped ref MistConstruction.State ǀconstruction_item", definitions);
        Assert.Contains("return ref MistConstruction.ReturnReference(ǀconstructionCall, ref item, ref ǀconstruction_item);", definitions);
        if(forwarded)
        {
            Assert.Matches(@"return ref MistConstruction\.ForwardReference\(ǀconstructionCall, MistConstruction\.Begin\(out var (__e\d+)\), ref (?:Probe\.)?Sink\.Identity\(\1, ref Probe\.Sink\.Source, ref Probe\.Sink\.ǀconstructed_Source\)\);", definitions);
        }
        else
        {
            Assert.Contains("return ref MistConstruction.ReturnReference(ǀconstructionCall, ref Probe.Sink.Source, ref Probe.Sink.ǀconstructed_Source);", definitions);
        }

        Assert.Matches(@"(?s)var (__e\d+) = MistConstruction\.Call\.Create\(\);\s*ref Probe\.Counted result = ref (?:Probe\.)?Sink\.Lend\(\1\);\s*ref MistConstruction\.State (ǀconstructed___e\d+) = ref \1\.ResultReference;.*?MistConstruction\.Assign\(MistConstruction\.Locate\(ref result, ref \2\)", body);
    }

    [Fact]
    public void ARefArgumentFromAnArrayCarriesTheSelectedElementsState()
    {
        var (_, _, field) = Types();
        var parameter = new Parameter("item", field.Type, new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref });
        var identity = new Method("Identity", field.Type, [parameter], new MemberModifiers { IsRef = true, IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(new ReturnStatement(Ref(parameter), field.Type, isRef: true)),
        };
        f.Sink.MethodsList.Add(identity);
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [field.Type]);
        var items = f.Local("items", array);
        var node = HandBuiltModel.Node();
        var element = new IndexExpression(node, Ref(items), HandBuiltModel.Literal(f.Int32, 0), field.Type);
        var alias = new LocalVariable("result", field.Type) { IsRef = true };
        var caller = HandBuiltModel.Block(Declare(alias, f.Call(identity, element)));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = Emitted(caller);

        Assert.Matches(@"Identity\((__e\d+), ref MistConstruction\.ReferenceArgument\(MistConstruction\.Element\(items, 0\), \1, 0\), ref \1\.Fallback\(0\)\)", body);
    }

    [Fact]
    public void ArrayRefBindingAndRebindingUseTheSameSelectedLocationForValueAndState()
    {
        var (_, _, field) = Types();
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [field.Type]);
        var items = f.Local("items", array);
        var alias = new LocalVariable("alias", field.Type) { IsRef = true };
        var node = HandBuiltModel.Node();
        var first = new IndexExpression(node, Ref(items), HandBuiltModel.Literal(f.Int32, 0), field.Type);
        var second = new IndexExpression(node, Ref(items), HandBuiltModel.Literal(f.Int32, 1), field.Type);
        var body = Emitted(HandBuiltModel.Block(Declare(alias, first), new RefRebindStatement(node, Ref(alias), second)));

        Assert.Matches(@"ref Probe\.Counted alias = ref MistConstruction\.ReturnLocation\((__e\d+), MistConstruction\.Element\(items, 0\)\);\s*ref MistConstruction\.State (ǀconstructed___e\d+) = ref \1\.ResultReference;", body);
        Assert.Matches(@"alias = ref MistConstruction\.ReturnLocation\((__e\d+), MistConstruction\.Element\(items, 1\)\);\s*ǀconstructed___e\d+ = ref \1\.ResultReference;", body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritingThroughAReturnedFieldUsesItsStateWithoutEscapingTheScopedParameter(bool throughAbstract)
    {
        var (contract, holder, field) = Types();
        var resource = (StructType)field.Type;
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        resource.FieldsList.Add(id);
        var reference = new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref };
        var input = new Parameter("input", resource, reference);
        var node = HandBuiltModel.Node();
        var projected = new MemberAccessExpression(node, Ref(input), id.Name, id.Type, member: new FieldResult(id, resource, []));
        var modifiers = new MemberModifiers { IsRef = true, Accessibility = Accessibility.Public };
        var slot = new Method("LendId", f.Int32, [new Parameter("value", resource, reference)], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        ConcreteType owner = throughAbstract ? holder : f.Sink;
        var method = new Method(slot.Name, f.Int32, [input], modifiers with { IsStatic = !throughAbstract })
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(projected, f.Int32, isRef: true)),
        };
        owner.MethodsList.Add(method);
        var argument = Ref(f.Local("item", resource));
        var target = throughAbstract ? Call(Ref(f.Local("lender", contract)), slot, argument) : f.Call(method, argument);

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(method, emitReadonly: false, writer, diagnostics);
        var store = new AssignmentExpression(node, target, HandBuiltModel.Literal(f.Int32, 0), f.Int32);
        var caller = Emitted(HandBuiltModel.Block(Run(store)));

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("return ref MistConstruction.ReturnReference(ǀconstructionCall, ref input.Id, ref "
            + "MistConstruction.State.Field(ref ǀconstruction_input, \"Probe.Counted.Id\"));", writer.ToString());
        Assert.Contains("MistConstruction.Assign(MistConstruction.ResultLocation(MistConstruction.Begin(out var ", caller);
    }

    [Fact]
    public void AProjectionPassedToAnAbstractSlotReachesItsResolvedBodyAndReturnsToTheCaller()
    {
        var (contract, holder, field) = Types();
        var resource = (StructType)field.Type;
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        resource.FieldsList.Add(id);
        var root = new Field("Root", resource, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        f.Sink.FieldsList.Add(root);
        var reference = new ParameterModifier { IsRef = true, Direction = ByRefDirection.Ref };
        var modifiers = new MemberModifiers { IsRef = true, Accessibility = Accessibility.Public };
        var input = new Parameter("target", f.Int32, reference);
        var slot = new Method("Select", f.Int32, [new Parameter("value", f.Int32, reference)], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var implementation = new Method(slot.Name, f.Int32, [input], modifiers)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(new ReturnStatement(Ref(input), f.Int32, isRef: true)),
        };
        holder.MethodsList.Add(implementation);
        var node = HandBuiltModel.Node();
        var projected = new MemberAccessExpression(node, Ref(root), id.Name, id.Type, member: new FieldResult(id, resource, []));
        var lender = new Parameter("lender", contract);
        var location = new Parameter("location", f.Int32, reference);
        var relay = new Method("Relay", f.Int32, [lender, location], modifiers with { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(new ReturnStatement(Call(Ref(lender), slot, Ref(location)), f.Int32, isRef: true)),
        };
        f.Sink.MethodsList.Add(relay);
        var selected = new LocalVariable("selected", f.Int32) { IsRef = true };
        var caller = HandBuiltModel.Block(Declare(selected, f.Call(relay, Ref(f.Local("provider", contract)), projected)),
            Run(Assign(selected, HandBuiltModel.Literal(f.Int32, 0))));
        f.Sink.MethodsList.Add(f.Function("WriteSelected", caller));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        TypeEmitter.EmitInterfaceMethod(slot, writer, diagnostics);
        MethodEmitter.Emit(implementation, emitReadonly: false, writer, diagnostics);
        MethodEmitter.Emit(relay, emitReadonly: false, writer, diagnostics);
        var definition = writer.ToString();
        var body = Emitted(caller);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("return ref Select(ref value);", definition);
        Assert.Contains("Select(MistConstruction.Receive(), ref target)", definition);
        Assert.Matches(@"var (ǀconstructed___e\d+) = ǀconstructionCall\.ProjectedArgument\(0\);\s*return ref MistConstruction\.ReturnReference\(ǀconstructionCall, ref target, ref \1\);", definition);
        Assert.Matches(@"MistConstruction\.Begin\(out var (__e\d+)\), ref lender\.Select\(\1, ref MistConstruction\.ReferenceArgument\(ref location, ref ǀconstructed___e\d+, \1, 0\)\)", definition);
        Assert.Matches(@"Relay\((__e\d+), provider, ref MistConstruction\.ReferenceArgument\(.*?, \1, 1\)\);\s*ref MistConstruction\.State ǀconstructed___e\d+ = ref \1\.ResultReference;", body);
        Assert.Contains("MistConstruction.Assign(MistConstruction.Locate(ref selected, ref ", body);
    }

    [Fact]
    public void AnAbstractRefGetterPublishesTheSelectedFieldStateToItsCaller()
    {
        var (contract, holder, field) = Types();
        var resource = (StructType)field.Type;
        var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = resource };
        resource.FieldsList.Add(id);
        var root = new Field("Root", resource, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = holder };
        holder.FieldsList.Add(root);
        var modifiers = new MemberModifiers { IsRef = true, Accessibility = Accessibility.Public };
        var slot = new Property("Selected", f.Int32, modifiers) { DeclaringType = contract, Getter = new PropertyAccessor() };
        contract.PropertiesList.Add(slot);
        var node = HandBuiltModel.Node();
        var projected = new MemberAccessExpression(node, Ref(root), id.Name, id.Type, member: new FieldResult(id, resource, []));
        var implementation = new Property(slot.Name, f.Int32, modifiers)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(projected, f.Int32, isRef: true)) },
        };
        holder.PropertiesList.Add(implementation);
        var accessed = new MemberAccessExpression(node, Ref(f.Local("provider", contract)), slot.Name, f.Int32,
            member: new PropertyResult(slot, contract, []));
        var store = new AssignmentExpression(node, accessed, HandBuiltModel.Literal(f.Int32, 0), f.Int32);

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        PropertyEmitter.Emit(implementation, emitReadonly: false, readonlyGetter: false, writer, diagnostics, self: holder);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("MistConstruction.GetterReturn(\"Selected\")", writer.ToString());
        Assert.Contains("MistConstruction.ReturnReference(ǀconstructionCall, ref Probe.Holder.Root.Id, ref ", writer.ToString());
        Assert.Contains("MistConstruction.Assign(MistConstruction.GetterLocation(", Emitted(HandBuiltModel.Block(Run(store))));
    }

    [Fact]
    public void AnArrayClosingCarriesElementStateIntoConstrainedDispatch()
    {
        var (contract, holder, _) = Types();
        var type = new TypeParameter("T", 0, f.Sink.Scope, declaringType: null);
        type.ConstraintsList.Add(new TypeConstraint(contract));
        var method = new Method("Replace", f.Int32, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(method);
        var array = f.Model.Type("Array<,>");
        var open = f.Model.Interner.GetOrCreateConstructedType(array, [type]);
        var closed = f.Model.Interner.GetOrCreateConstructedType(array, [holder]);
        var items = new Parameter("items", open);
        var node = HandBuiltModel.Node();
        var element = new IndexExpression(node, Ref(items), HandBuiltModel.Literal(f.Int32, 0), type);
        var body = HandBuiltModel.Block(Run(Call(element, method)));
        var generic = f.Function("ReplaceInArray", body, items);
        generic.TypeParametersList.Add(type);
        f.Sink.MethodsList.Add(generic);
        var call = new InvocationExpression(node, new MethodReferenceExpression(node, generic),
            [Ref(f.Local("holders", closed))], f.Void, generic, [closed]);
        f.Sink.MethodsList.Add(f.Function("CallWithHolder", HandBuiltModel.Block(Run(call))));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);

        Assert.Contains(".Constrained(MistConstruction.Element(items, 0),", Emitted(body));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodGroupSnapshotsItsConcreteReceiverState(bool constrained)
    {
        var (contract, holder, _) = Types();
        var method = new Method("Replace", f.Int32, [], default)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Return(HandBuiltModel.Literal(f.Int32, 4))),
        };
        holder.MethodsList.Add(method);
        var type = new TypeParameter("T", 0, f.Sink.Scope, declaringType: null);
        type.ConstraintsList.Add(new TypeConstraint(contract));
        var slot = new Method("Replace", f.Int32, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var local = f.Local("holder", constrained ? type : holder);
        var callback = f.Local("replace", f.Model.Interner.GetOrCreateFunctionType([], f.Int32));
        var node = HandBuiltModel.Node();
        var group = new FunctionReferenceExpression(node, Ref(local), constrained ? slot : method, callback.Type);
        var call = new InvocationExpression(node, Ref(callback), [], f.Int32, null, []);
        var block = HandBuiltModel.Block(Declare(local, new DefaultExpression(node, local.Type)),
            Declare(callback, group), Declare(f.Local("result", f.Int32), call));
        f.Sink.MethodsList.Add(f.Function("CaptureReplacement", block));

        using var construction = ConstructionLowering.Enter();
        ConstructionLowering.DiscoverCalls(f.Model.Model);
        var body = Emitted(block);
        var writer = new CSharpWriter();
        ConstructionLowering.Emit(writer);

        if(constrained)
        {
            Assert.Matches(@"MistConstruction\.RememberConstrained<System\.Func<int>, T>\((__e\d+)\.Value\.Replace, \1\.Constructed\)", body);
            Assert.Contains("typeof(TReceiver).IsValueType ? Remember(target, receiver) : Remember(target)", writer.ToString());
        }
        else
        {
            Assert.Matches(@"Read<Probe\.Holder>\(holder, ǀconstructed___e\d+\) is var (__e\d+) \? "
                + @"MistConstruction\.Remember<System\.Func<int>>\(\1\.Value\.Replace, \1\.Constructed\)", body);
        }

        Assert.Contains("receiver.Copy()", writer.ToString());
        Assert.Contains("call.WithReceiver(State.Alias(receiver))", writer.ToString());
        Assert.Contains("MistConstruction.Invoke<System.Func<int>, int, int>", body);
    }

    private (AbstractType Contract, StructType Holder, Field Field) Types()
    {
        var contract = new AbstractType("IHolder", "Probe", null, null, null);
        var resource = HandBuiltModel.Struct("Counted");
        resource.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        resource.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = resource });
        var holder = HandBuiltModel.Struct("Holder");
        holder.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        holder.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = holder });
        holder.BaseAbstractTypes.Add(contract);
        var field = new Field("Child", resource, OwnershipKind.Unrestricted, default) { DeclaringType = holder };
        holder.FieldsList.Add(field);
        f.AddSourceTypes(resource, holder, contract, f.Sink);
        return (contract, holder, field);
    }

    private static InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var node = HandBuiltModel.Node();
        return new InvocationExpression(node, new MemberAccessExpression(node, receiver, method.Name, method.ReturnType),
            arguments, method.ReturnType, method, []);
    }
}