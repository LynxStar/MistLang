using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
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
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class LentCopyEmissionTests
{
    [Theory]
    [InlineData(false, "__Operator_0")]
    [InlineData(true, "__Convert_0")]
    public void AnAsyncOperationUsesTheOwnersCell(bool conversion, string name)
    {
        var model = new HandBuiltModel();
        var type = MixedStruct(model);
        var target = model.Type("Int32");
        var item = new LocalVariable("item", type) { Ownership = OwnershipKind.Owned };
        var source = CloneFragments.Ref(item);
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var modifiers = new MemberModifiers { IsAsync = true, IsStatic = true };
        var cast = new CastOperator(target, parameter, false, modifiers) { DeclaringType = type, Body = HandBuiltModel.Block() };
        var op = new Operator(OperatorKind.Minus, target, [parameter], modifiers) { DeclaringType = type, Body = HandBuiltModel.Block() };
        Expression use = conversion
            ? new CastExpression(source.Node, source, target, [new ConversionFunction(cast, type, target)], target)
            : new UnaryExpression(source.Node, UnaryOperatorKind.Negate, source, target) { Operator = op, ParameterTypes = [type] };
        Root(model, use);
        using var demand = CloneDemand.Enter(model.Model);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        var fresh = new NewExpression(source.Node, type, [], null, [], []);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(item, fresh), CloneFragments.Return(use));

        Assert.True(AsyncOperatorEmitter.Emit(conversion ? cast : op, writer, diagnostics));
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains($"{name}(MistAsyncLoan<Mixed> p)", emitted);
        Assert.Contains("item.Value = new Mixed();", emitted);
        Assert.Contains($"{name}(new MistAsyncLoan<Mixed>((() => ref item.Value)))", emitted);
        Assert.DoesNotContain("item.Clone()", emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyableOwnedIndexerParameterRequiresLocationOnlyForAStruct(bool structure)
    {
        var reader = HandBuiltModel.Class("Reader");
        var type = structure ? (IMistType)HandBuiltModel.OwnedStruct("Gauge") : HandBuiltModel.Class("Gauge");
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var indexer = new Indexer(new HandBuiltModel().Type("Int32"), [parameter], CloneFragments.Public)
        {
            DeclaringType = reader,
            DeclarationNode = HandBuiltModel.Node(),
            Getter = new PropertyAccessor(),
        };
        reader.IndexersList.Add(indexer);
        var receiver = CloneFragments.Ref(new LocalVariable("reader", reader));
        var argument = CloneFragments.Ref(new LocalVariable("value", type));
        var access = new IndexExpression(HandBuiltModel.Node(), receiver, argument, indexer.Type) { Indexer = indexer, ParameterType = type };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        IndexerEmitter.Emit(indexer, false, false, writer, diagnostics);

        if(structure)
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
            Assert.Equal(new EnumValue("the indexer cannot take a borrowed struct by location. Use a named method with a borrowed parameter"), diagnostic.Arguments[1]);
            Assert.DoesNotContain("this[Gauge p]", writer.ToString());
        }
        else
        {
            Assert.Contains("this[Gauge p]", writer.ToString());
            Assert.Equal("reader[value]", BodyEmitter.Render(access, diagnostics));
            Assert.Empty(diagnostics.ToImmutableArray());
        }
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void AnIndexerTakingARefParameterIsRefusedOnceAtTheParameter(bool isReadonly, bool cloned, bool refused)
    {
        var reader = HandBuiltModel.Class("Reader");
        reader.CloneSource = cloned ? HandBuiltModel.Class("Source") : null;
        var integer = new HandBuiltModel().Type("Int32");
        var parameter = new Parameter("i", integer, new ParameterModifier(isReadonly, true, OwnershipKind.Unrestricted, isReadonly ? ByRefDirection.In : ByRefDirection.Ref));
        var indexer = new Indexer(integer, [parameter], CloneFragments.Public)
        {
            DeclaringType = reader,
            DeclarationNode = HandBuiltModel.Node(),
            Getter = new PropertyAccessor(),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        IndexerEmitter.Emit(indexer, false, false, writer, diagnostics);

        Assert.Equal(refused ? [BackendDiagnostics.AsyncLenderUnavailable.Number] : [], diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number));
        Assert.Equal(isReadonly, writer.ToString().Contains("this[", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void BorrowingConversionUsesTheOperandLocationWithoutDemandingACopy(bool implicitly, bool fresh)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var target = model.Type("Int32");
        var node = HandBuiltModel.Node();
        var source = fresh ? (Expression)new NewExpression(node, type, [], null, [], []) : CloneFragments.Ref(new LocalVariable("value", type));
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var conversion = new CastOperator(target, parameter, implicitly, default) { DeclaringType = (StructType)type };
        ((StructType)type).CastOperatorsList.Add(conversion);
        var function = new ConversionFunction(conversion, type, target);
        Expression cast = implicitly ? new ImplicitConversionExpression(node, source, target, [function])
            : new CastExpression(node, source, target, [function], target);
        Root(model, cast);

        using var demand = CloneDemand.Enter(model.Model);

        Assert.False(CloneDemand.Constructs((StructType)type));
        var argument = fresh ? "(new Mixed[] { new Mixed() })[0]" : "value";
        Assert.Equal($"Mixed.__mistBorrowCast0(ref {argument})", BodyEmitter.Render(cast, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("borrowed", "mixed", false, false)]
    [InlineData("borrowed", "readonly", false, true)]
    [InlineData("borrowed", "mixed", true, false)]
    [InlineData("borrowed", "plain", false, false)]
    [InlineData("frozen", "mixed", false, false)]
    [InlineData("borrowed ref", "mixed", false, false)]
    [InlineData("readonly ref", "mixed", false, false)]
    public void AReadonlyBorrowKeepsItsCopyAndAMutableBorrowNeedsNoClone(string tier, string shape, bool fresh, bool cloned)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed(shape == "readonly" ? "mixed" : shape);
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.Modifiers = structure.Modifiers with { IsReadonly = shape == "readonly" };
        structure.DerivedClone = new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, IsDerivedClone = true };
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, tier)], default);
        var argument = fresh ? (Expression)new NewExpression(HandBuiltModel.Node(), type, [], null, [], []) : CloneFragments.Ref(new LocalVariable("value", type));
        var call = CloneFragments.Call(callee, null, 0, argument);
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal(cloned, CloneDemand.Emits(structure));
        Assert.Equal(cloned, BodyEmitter.Render(call, new DiagnosticBag()).Contains("value.Clone()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false, "Read(value.Clone(), 1);")]
    [InlineData(true, false, "int __e1 = Tick();\nRead(value.Clone(), __e1);")]
    [InlineData(true, true, "Read(new Mixed(), Tick());")]
    public void AReadonlyBorrowCopiesAfterTheWrittenArgumentCall(bool writtenCall, bool fresh, string expected)
    {
        var model = new HandBuiltModel();
        var type = MixedStruct(model);
        type.Modifiers = type.Modifiers with { IsReadonly = true };
        var number = model.Type("Int32");
        var read = new Method("Read", number, [LendingConventionTests.Declared(type, "borrowed"), new Parameter("n", number)], default);
        Expression argument = fresh ? new NewExpression(HandBuiltModel.Node(), type, [], null, [], [])
            : CloneFragments.Ref(new LocalVariable("value", type));
        Expression other = writtenCall ? CloneFragments.Call(new Method("Tick", number, [], default), null, 0)
            : HandBuiltModel.Literal(number, 1L);
        var call = CloneFragments.Call(read, null, 0, argument, other);
        Root(model, call);

        using var demand = CloneDemand.Enter(model.Model);
        using var plan = UnitHoisting.Plan(call);
        if(writtenCall && !fresh)
        {
            Assert.Same(other, Assert.Single(plan.Steps).Expression);
        }
        else
        {
            Assert.True(plan.IsEmpty);
        }

        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitStatement(new ExpressionStatement(call), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal(expected, writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    [Theory]
    [InlineData(false, "Change(ref holder.Held)")]
    [InlineData(true, "Change(ref (new Mixed[] { holder.Held.Clone() })[0])")]
    public void AFieldBorrowClonesOwnedFieldsOnlyForPrivateStorage(bool readOnly, string expected)
    {
        var f = new LifetimeFragments();
        var type = MixedStruct(f.Model);
        var holder = LifetimeFragments.Ref(f.Local("holder", f.Holder));
        var field = new Field("Held", type, default, new MemberModifiers { IsReadonly = readOnly }) { DeclaringType = f.Holder };
        var access = new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, type, member: new FieldResult(field, f.Holder, []));
        var callee = new Method("Change", f.Void, [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, access);
        Root(f.Model, call);
        using var demand = CloneDemand.Enter(f.Model.Model);

        Assert.Equal(expected, BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.Equal(readOnly, CloneDemand.Emits(type));
    }

    [Fact]
    public void APrivateConversionOperandConstructsItsOwnedFields()
    {
        var model = new HandBuiltModel();
        var type = MixedStruct(model);
        var target = model.Type("Int32");
        var source = CloneFragments.Ref(new LocalVariable("item", type) { IsReadonly = true });
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var conversion = new CastOperator(target, parameter, false, default) { DeclaringType = type };
        type.CastOperatorsList.Add(conversion);
        var cast = new CastExpression(HandBuiltModel.Node(), source, target, [new ConversionFunction(conversion, type, target)], target);
        Root(model, cast);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.True(CloneDemand.Constructs(type));
        Assert.Equal("Mixed.__mistBorrowCast0(ref (new Mixed[] { item.__CopyOwned() })[0])", BodyEmitter.Render(cast, new DiagnosticBag()));
    }

    [Fact]
    public void OnlyThePrivateSwitchArmClonesItsOwnedFields()
    {
        var f = new LifetimeFragments();
        var type = MixedStruct(f.Model);
        var node = HandBuiltModel.Node();
        var item = CloneFragments.Ref(new LocalVariable("item", type) { IsReadonly = true });
        var selection = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, item),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, LifetimeFragments.Ref(f.Local("other", type))),
        ], type);
        var callee = new Method("Change", f.Void, [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, selection);
        Root(f.Model, call);
        using var demand = CloneDemand.Enter(f.Model.Model);

        var emitted = BodyEmitter.Render(call, new DiagnosticBag());

        Assert.Contains("? ref (new Mixed[] { item.Clone() })[0]", emitted);
        Assert.Contains("? ref other :", emitted);
    }

    [Fact]
    public void APrivateBorrowClonesOnceBeforeAHoistedArgument()
    {
        var f = new LifetimeFragments();
        var type = MixedStruct(f.Model);
        var unit = new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() };
        var item = CloneFragments.Ref(new LocalVariable("item", type) { IsReadonly = true });
        var callee = new Method("Change", f.Void, [LendingConventionTests.Declared(type, "borrowed"), new Parameter("n", unit)], default);
        var call = CloneFragments.Call(callee, null, 0, item, LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(unit))));
        Root(f.Model, call);
        using var demand = CloneDemand.Enter(f.Model.Model);
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();

        BodyEmitter.EmitSequenced(call, null, writer, new DiagnosticBag());

        Assert.Equal("Mixed __e1 = item.Clone();\nawait pending;\nChange(ref __e1, Standard.Void.Instance);\n", writer.ToString().ReplaceLineEndings("\n"));
    }

    private static StructType MixedStruct(HandBuiltModel model)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.DerivedClone = new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, IsDerivedClone = true };
        return structure;
    }

    [Fact]
    public void ACoalescedArgumentAfterAwaitBorrowsTheSelectedLocation()
    {
        var f = new LifetimeFragments();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        f.Model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.DerivedClone = new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, IsDerivedClone = true };
        var callee = new Method("Change", f.Void, [LendingConventionTests.Declared(type, "borrowed"), new Parameter("n", f.Int32)], default);
        var maybe = LifetimeFragments.Ref(f.Local("maybe", f.Optional(type)));
        var selected = new CoalesceExpression(HandBuiltModel.Node(), maybe, LifetimeFragments.Ref(f.Local("fallback", type)), type);
        var call = CloneFragments.Call(callee, null, 0, selected, LifetimeFragments.Drop(f.Local("pending", f.ValueTaskOf(f.Int32))));
        Root(f.Model, call);
        using var demand = CloneDemand.Enter(f.Model.Model);
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitSequenced(call, null, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("bool __e1 = maybe.HasValue;\nint __e2 = await pending;\nChange(ref (__e1 ? ref MistOwnership.PresentPayload(ref maybe)[0] : ref fallback), __e2);", writer.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ADeclaredCloneIsNotCalledForABorrow()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", type)));
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.False(CloneDemand.Emits(structure));
        Assert.Equal("Change(ref value)", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInaccessibleCloneDoesNotMakeAnExistingCallUncompilable(bool field)
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        var declaring = field ? (ConcreteType)structure.FieldsList.Single(slot => slot.Name == "Own").Type : structure;
        declaring.MethodsList.Add(new Method("Clone", declaring, [], CloneFragments.Public with { Accessibility = Accessibility.Private }) { DeclaringType = declaring });
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, "borrowed")], default);
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", type)));
        Root(model, call);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.False(CloneDemand.Emits(structure));
        Assert.Equal("Change(ref value)", BodyEmitter.Render(call, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("borrowed", "owned struct")]
    [InlineData("borrowed", "linear struct")]
    [InlineData("borrowed", "affine struct")]
    [InlineData("borrowed", "owned class")]
    [InlineData("frozen", "owned struct")]
    [InlineData("borrowed ref", "owned struct")]
    public void ACalleeDoesNotReleaseWhatItBorrows(string tier, string shape)
    {
        var model = new HandBuiltModel();
        var type = (ConcreteType)LendingConventionTests.Type(shape);
        if(shape == "owned struct")
        {
            var (structure, clones) = StructCopyDecisionTests.Mixed("mixed");
            type = (ConcreteType)structure;
            model.Model.Clones = clones;
            var field = (ConcreteType)type.FieldsList.Single(slot => slot.Name == "Own").Type;
            field.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = field, Body = HandBuiltModel.Block() });
        }
        else
        {
            type.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = type, Body = HandBuiltModel.Block() });
        }

        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, tier)], default)
        {
            Body = HandBuiltModel.Block(),
        };

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(callee, callee.Body, writer, new DiagnosticBag());

        var emitted = writer.ToString();
        Assert.DoesNotContain("p.Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("finally", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitDropDoesNotAddAnAutomaticRelease(bool conditional)
    {
        var fragments = new LifetimeFragments();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        fragments.Model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", fragments.Void, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var drop = LifetimeFragments.Run(LifetimeFragments.DropOf(LifetimeFragments.Ref(parameter)));
        var body = HandBuiltModel.Block(conditional ? fragments.If(HandBuiltModel.Block(drop)) : drop);
        var method = fragments.Function("Take", body, parameter);

        using var demand = CloneDemand.Enter(fragments.Model.Model);
        var emitted = LifetimeFragments.EmittedMethod(method);

        Assert.Equal(1, emitted.Split("p.Drop();", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("finally", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("MistOwnership", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void PassingABorrowOnReleasesNothing()
    {
        var fragments = new LifetimeFragments();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        fragments.Model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", fragments.Void, [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var parameter = LendingConventionTests.Declared(type, "borrowed");
        var forwarding = fragments.Function("Forward", HandBuiltModel.Block(), LendingConventionTests.Declared(type, "borrowed"));
        var call = fragments.Call(forwarding, LifetimeFragments.Ref(parameter));
        var method = fragments.Function("Take", HandBuiltModel.Block(LifetimeFragments.Run(call)), parameter);

        using var demand = CloneDemand.Enter(fragments.Model.Model);
        var emitted = LifetimeFragments.EmittedMethod(method);

        Assert.DoesNotContain("finally", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("p.Drop();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorWithoutCallSiteCloningDoesNotReleaseTheLender()
    {
        var model = new HandBuiltModel();
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.MethodsList.Add(new Method("Drop", model.Type("Void"), [], CloneFragments.Public) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var op = new Operator(OperatorKind.Plus, type, [LendingConventionTests.Declared(type, "borrowed")], default) { Body = HandBuiltModel.Block() };

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(op, op.Body, writer, new DiagnosticBag());

        Assert.DoesNotContain("p.Drop();", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AStructWithAnInaccessibleDropIsLentInPlace()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var structure = (StructType)type;
        structure.DerivedClone = new Method("Clone", type, [], CloneFragments.Public) { DeclaringType = structure, IsDerivedClone = true };
        structure.MethodsList.Add(new Method("Drop", model.Type("Int32"), [], CloneFragments.Public with { Accessibility = Accessibility.Private }) { DeclaringType = structure, Body = HandBuiltModel.Block() });
        var callee = new Method("Change", model.Type("Void"), [LendingConventionTests.Declared(type, "borrowed")], default) { Body = HandBuiltModel.Block() };
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", type)));
        Root(model, call);

        using var demand = CloneDemand.Enter(model.Model);
        var writer = new CSharpWriter();
        BodyEmitter.EmitMethodBody(callee, callee.Body, writer, new DiagnosticBag());

        Assert.Equal("Change(ref value)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.DoesNotContain("Released(p)", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("p.Drop()", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOpenOwnedArgumentForwardsTheSameLocation()
    {
        var (type, clones) = StructCopyDecisionTests.Mixed("mixed");
        var model = new HandBuiltModel();
        model.Model.Clones = clones;
        var open = (TypeParameter)LendingConventionTests.Type("owned type parameter");
        var parameter = LendingConventionTests.Declared(open, "borrowed");
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "HolderExtensions",
            ResolvedReceiverType = HandBuiltModel.Class("Holder"),
        };
        block.TypeParametersList.Add(open);
        var callee = new Method("Read", model.Type("Void"), [parameter], new MemberModifiers { IsStatic = true }) { DeclaringBlock = block };
        var call = CloneFragments.Call(callee, null, 0, CloneFragments.Ref(new LocalVariable("value", open)));
        Root(model, call);
        var caller = new Method("Forward", model.Type("Void"), [], default);
        caller.TypeParametersList.Add(open);
        model.Model.ConstructorConstraintClosures.RecordMethod(caller, [type], TypeSubstitution.Empty.With(open, type), call.Node);
        using var demand = CloneDemand.Enter(model.Model);

        Assert.Equal("HolderExtensions.Read<T>(ref value)", BodyEmitter.Render(call, new DiagnosticBag()));
        Assert.False(CloneDemand.Constructs((StructType)type));
    }

    [Theory]
    [InlineData(true, "MistOptionalLoan<Gauge>")]
    [InlineData(false, "Union_Gauge_Other.Borrow")]
    public void AGenericBorrowLendsTheMemberOfItsClosedCarrier(bool optional, string carrier)
    {
        var model = new HandBuiltModel();
        var open = LendingConventionTests.Type("owned type parameter");
        var structure = HandBuiltModel.OwnedStruct("Gauge");
        var composite = new UnionType([open, optional ? model.Type("Void") : HandBuiltModel.Class("Other")]);
        var parameter = LendingConventionTests.Declared(composite, "borrowed");
        var callee = new Method("Use", model.Type("Void"), [parameter], default);
        var lender = LendingConventionTests.Declared(open, "borrowed");
        var call = CloneFragments.Call(callee, null, 0, LifetimeFragments.Ref(lender));
        using var closing = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([(TypeParameter)open], [structure]));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitBlock(HandBuiltModel.Block(new ExpressionStatement(call)), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal($"scoped {carrier} p", ParameterEmitter.Emit([parameter], diagnostics, method: callee));
        Assert.Equal($"Use(new {carrier}(ref p));\n", writer.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void TheRuntimeLendsAndReturnsTheSameSlot()
    {
        var writer = new CSharpWriter();
        LifetimeLowering.Emit(writer);
        var emitted = writer.ToString().ReplaceLineEndings("\n");

        Assert.Contains("ref T Lent<T>(ref T slot, T value, scoped ref bool owned) where T : allows ref struct\n    {\n        slot = value;\n        owned = true;\n        return ref slot;", emitted, StringComparison.Ordinal);
        Assert.Contains("ref T Lent<T>(ref T slot, T value) where T : allows ref struct\n    {\n        slot = value;\n        return ref slot;", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("LendCopy", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ATrackedFreshArgumentLendsTheSlotTheCallerReleases()
    {
        var model = new HandBuiltModel();
        var type = (StructType)LendingConventionTests.Type("linear struct");
        var returns = model.Type("Void");
        type.MethodsList.Add(new Method("Drop", returns, [], CloneFragments.Public) { DeclaringType = type, Body = HandBuiltModel.Block() });
        var callee = new Method("Stamp", returns, [LendingConventionTests.Declared(type, "borrowed")], default);
        var fresh = new NewExpression(HandBuiltModel.Node(), type, [], null, [], []);
        var call = CloneFragments.Call(callee, null, 0, fresh);
        var body = HandBuiltModel.Block(new ExpressionStatement(call));
        using var lifetimes = LifetimeLowering.Enter(body, tiers: LocalTiers.Declared);

        var emitted = LifetimeFragments.Emitted(body);

        Assert.Matches(@"Stamp\(ref MistOwnership\.Lent\(ref (__e\d+), new Ticket\(\), ref __e\d+\)\);[\s\S]*\1\.Drop\(\);", emitted);
    }

    private static void Root(HandBuiltModel model, Expression expression)
    {
        var assembly = model.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(new CompilationUnit
        {
            SourcePath = "hand-built.mist",
            HasTopLevelStatements = true,
            TopLevelMethod = new Method("Run", model.Type("Void"), [], CloneFragments.Public)
            {
                Body = HandBuiltModel.Block(new ExpressionStatement(expression)),
            },
        });
    }
}