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
public sealed class AsyncMemberMeetingTests
{
    private readonly LifetimeFragments f = new();
    private readonly StructType meter = HandBuiltModel.Struct("Meter");
    private readonly CSharpWriter writer = new();
    private readonly DiagnosticBag diagnostics = new();
    private readonly Field count;

    public AsyncMemberMeetingTests()
    {
        count = new Field("Count", f.Int32, default, default) { DeclaringType = meter };
        meter.FieldsList.Add(count);
        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.AddRange([meter, f.Box, f.Sink]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        _ = f.Model.Model.RegisterType(((ConstructedType)f.Task).Definition);
        f.Model.Model.TaskDrops.RecordDrop(f.Risky);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheAccessorBodyThatWritesInlineStorageRequiresACell(bool writes)
    {
        var type = HandBuiltModel.Struct("Meter");
        var field = new Field("N", type, OwnershipKind.Unrestricted, default) { DeclaringType = type };
        var read = Ref(field);
        Expression expression = writes ? new AssignmentExpression(read.Node, read, LifetimeFragments.Fresh(type), type) : read;
        var body = HandBuiltModel.Block(Return(expression));

        Assert.Equal(writes, AsyncReceiverWrites.Of(type, default, body));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StructAccessorUsesItsReceiversStorageWhenItWrites(bool setter)
    {
        var property = new Property("Level", f.Int32, default)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(setter ? Ref(count) : Add(Ref(count), f.Call(f.Risky)))) },
            Setter = setter ? new PropertyAccessor { Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))) } : null,
        };
        meter.PropertiesList.Add(property);
        var local = f.Local("m", meter);
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), property.Name, f.Int32, member: new PropertyResult(property, meter, []));
        var use = setter ? (Expression)new AssignmentExpression(access.Node, access, Number(5), f.Int32) : access;
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        PropertyEmitter.Emit(property, false, readonlyGetter: setter, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(local, Fresh(meter)), Run(use)), writer, diagnostics);

        var code = Result();
        if(setter)
        {
            Assert.Contains("StrongBox<Meter> @this, int value", code);
            Assert.Contains("@this.Value.Count = await Sink.Risky()", code);
            Assert.Contains("await Meter.__Set_Level_0(m, 5)", code);
            Assert.Contains("readonly int Level", code);
            Assert.DoesNotContain("readonly get", code);
        }
        else
        {
            Assert.Contains("Meter @this)", code);
            Assert.Contains("@this.Count + await Sink.Risky()", code);
            Assert.Contains("await Meter.__Get_Level_0(m)", code);
            Assert.DoesNotContain("StrongBox", code);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexerUsesTheSameStorageAsItsIndexOrValueArgument(bool setter)
    {
        var read = Add(Ref(count), f.Call(f.Risky));
        var item = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(setter ? Ref(count) : read)) },
            Setter = setter ? new PropertyAccessor { Body = HandBuiltModel.Block(Declare(f.Local("result", f.Int32), read)) } : null,
        };
        meter.IndexersList.Add(item);
        var m = f.Local("m", meter);
        var change = new Method("Change", f.Int32, [ByRef("m", meter)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var argument = f.Call(change, Ref(m));
        var index = new IndexExpression(HandBuiltModel.Node(), Ref(m), setter ? Number(1) : argument, f.Int32) { Indexer = item };
        Expression use = setter ? new AssignmentExpression(index.Node, index, argument, f.Int32) : index;
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        IndexerEmitter.Emit(item, false, readonlyGetter: setter, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(m, Fresh(meter)), Run(use)), writer, diagnostics);

        var code = Result();
        Assert.Contains("StrongBox<Meter> @this, int index", code);
        Assert.Contains("@this.Value.Count", code);
        if(setter)
        {
            Assert.Contains("__Set_Item_0(m, 1, Sink.Change(ref m.Value))", code);
            Assert.Contains("readonly int this[int index]", code);
            Assert.DoesNotContain("readonly get", code);
        }
        else
        {
            Assert.Contains("__Get_Item_0(m, Sink.Change(ref m.Value))", code);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InheritedMixedIndexerIsRefusedAtTheReadOrWrite(bool setter)
    {
        var item = MixedIndexer();
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = meter;
        var node = HandBuiltModel.Node(37);
        var index = new IndexExpression(node, Ref(f.Local("m", child)), Number(1), f.Int32) { Indexer = item };
        Expression use = setter ? new AssignmentExpression(node, index, Number(5), f.Int32) : index;
        f.Sink.MethodsList.Add(f.Function("Use", HandBuiltModel.Block(Run(use))));
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        Assert.True(AsyncMemberUses.Refused(f.Model.Model, diagnostics));
        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains("an indexer with a suspending accessor inherited from struct 'Meter' on 'Child'", diagnostic.Message);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void AnIndexerWithASuspendingAccessor_IsNotDeclaredAgainOnTheDerivedStruct()
    {
        _ = MixedIndexer();
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = meter;
        var flattened = new StructFlattener(diagnostics).Flatten(child);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        Assert.Empty(AbsorbedIndexers.Of(child, flattened));
    }

    [Fact]
    public void IndexerOnThisInsideAFlattenedMemberIsCheckedAgainstTheHoldingStruct()
    {
        var item = MixedIndexer();
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = meter;
        var node = HandBuiltModel.Node(37);
        var index = new IndexExpression(node, new ThisExpression(node, meter), Number(1), f.Int32) { Indexer = item };
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        using var holding = FieldReceiver.Holding(child, child.Name, [count]);

        BodyEmitter.EmitExpression(index, writer, diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Contains("inherited from struct 'Meter' on 'Child'", diagnostic.Message);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ConstructorAndSubsequentWriterEachReceiveTheStorageTheyInitialize()
    {
        var n = new Parameter("n", f.Int32);
        var bump = new Method("Bump", f.Void, [], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))),
        };
        var node = HandBuiltModel.Node();
        var initialize = new InvocationExpression(node, new MethodReferenceExpression(node, bump), [], f.Void, bump, []);
        var ctor = new Constructor("Meter", meter, [n], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, Ref(n))), Run(initialize)),
        };
        meter.ConstructorsList.Add(ctor);
        meter.MethodsList.Add(bump);
        var m = f.Local("m", meter);
        var creation = new NewExpression(node, meter, [Number(4)], ctor, [], [f.Int32]);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Ref(m), bump.Name, f.Void), [], f.Void, bump, []);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        ConstructorEmitter.Emit(ctor, meter, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(m, creation), Run(call)), writer, diagnostics);

        var code = Result();
        Assert.Contains("await Meter.Bump(@this)", code);
        Assert.Contains("return @this.Value;", code);
        Assert.Contains("m.Value = await Meter.__Create_Meter_0(4)", code);
        Assert.Contains("await Meter.Bump(m)", code);
    }

    [Fact]
    public void RefParameterReceivesTheAwaitedOperatorResultInItsCell()
    {
        var left = new Parameter("left", meter);
        var op = new Operator(OperatorKind.Plus, meter, [left, new Parameter("right", meter)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(f.Call(f.Risky)), Return(Ref(left))),
        };
        meter.OperatorsList.Add(op);
        var target = ByRef("m", meter);
        var value = new Parameter("d", meter);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Ref(target), BinaryOperatorKind.Add, Ref(value), meter)
        {
            Operator = op,
            ParameterTypes = [meter, meter],
        };
        var add = f.Function("Add", HandBuiltModel.Block(Run(new AssignmentExpression(sum.Node, Ref(target), sum, meter))), target, value);
        f.Sink.MethodsList.Add(add);
        var m = f.Local("m", meter);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        MethodEmitter.Emit(add, false, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(m, Fresh(meter)), Run(f.Call(add, Ref(m), Ref(m)))), writer, diagnostics);

        var code = Result();
        Assert.Contains("StrongBox<Meter> m, Meter d", code);
        Assert.Contains("m.Value = (await Meter.__Operator_0(m.Value, d))", code);
        Assert.Contains("await Sink.Add(m, m.Value)", code);
    }

    [Fact]
    public void ConstructorRefParameterIsSharedByCallerFactoryAndInitializer()
    {
        var n = ByRef("n", f.Int32);
        var ctor = new Constructor("Box", f.Box, [n], default)
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(n), f.Call(f.Risky), f.Int32))),
        };
        f.Box.ConstructorsList.Add(ctor);
        var local = f.Local("n", f.Int32);
        var creation = new NewExpression(HandBuiltModel.Node(), f.Box, [Ref(local)], ctor, [], [f.Int32]);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        ConstructorEmitter.Emit(ctor, f.Box, writer, diagnostics);
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(local, Number(4)), Run(creation)), writer, diagnostics);

        var code = Result();
        Assert.Contains("__Create_Box_0(System.Runtime.CompilerServices.StrongBox<int> n)", code);
        Assert.Contains("await @this.__Initialize_Box_0(n)", code);
        Assert.Contains("n.Value = await Sink.Risky()", code);
        Assert.Contains("await Box.__Create_Box_0(n)", code);
    }

    [Fact]
    public void ResumedRefLocalNamesTheOwnerInsideTheCellPassedToTheAwaitedCall()
    {
        var n = f.Local("n", f.Int32);
        var alias = new LocalVariable("r", f.Int32) { IsRef = true };
        var bump = f.Function("Bump", HandBuiltModel.Block(Run(f.Call(f.Risky))), ByRef("n", f.Int32));
        f.Sink.MethodsList.Add(bump);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(n, Number(3)), Declare(alias, Ref(n)), Run(f.Call(bump, Ref(n))),
            Run(Assign(alias, Add(Ref(alias), Number(1)))), Return(Ref(alias))), writer, diagnostics);

        var code = Result();
        Assert.Contains("StrongBox<int>", code);
        Assert.Contains("await Sink.Bump(n)", code);
        Assert.Contains("n.Value = n.Value + 1", code);
        Assert.Contains("return n.Value;", code);
        Assert.DoesNotContain("ref int r", code);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    [InlineData(true, false, true)]
    public void OnlyConcreteCallsPassTheWritingStructByCell(bool dispatch, bool structure, bool boxed)
    {
        var (contract, slot, implementation) = WritingSlot();
        var node = HandBuiltModel.Node(37);
        var target = dispatch ? slot : implementation;
        var local = f.Local("receiver", target.DeclaringType);
        var receiver = Ref(local);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, receiver, "Bump", f.Void), [], f.Void, target, []);
        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(contract);
        var initial = new NewExpression(node, structure ? (MemberType)meter : other, [], null, [], []);
        var erased = f.Local("erased", UnknownType.Instance);
        var unused = f.Local("unused", UnknownType.Instance);
        var pattern = new TypeTestPattern(node, contract, local);
        var test = new IsPatternExpression(node, Ref(erased), pattern, f.Model.Type("Boolean"));
        var body = boxed
            ? HandBuiltModel.Block(Declare(unused, Fresh(meter)), Declare(erased, initial), Run(test), Run(call))
            : HandBuiltModel.Block(Declare(local, initial), Run(call));
        var use = f.Function("Use", body);
        f.Sink.MethodsList.Add(use);

        AssertSlotUse(use, dispatch ? "receiver.Bump();" : "Meter.Bump(receiver)");
    }

    [Fact]
    public void AbstractBridgeCopiesItsCellBackAndDirectCallsCanSupplyTheirOwnCell()
    {
        var (_, _, implementation) = WritingSlot();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        MethodEmitter.Emit(implementation, false, writer, diagnostics, meter);
        var emitted = true;
        AsyncSlotBridgeEmitter.Emit(meter, writer, diagnostics, ref emitted);

        var code = Result();
        Assert.Contains("Bump(new System.Runtime.CompilerServices.StrongBox<Meter>(this))", code);
        Assert.Contains("StrongBox<Meter> @this)", code);
        Assert.Contains("""
            void IBump.Bump()
            {
                var __slotCell = new System.Runtime.CompilerServices.StrongBox<Meter>(this);
                Meter.Bump(__slotCell).GetAwaiter().GetResult();
                this = __slotCell.Value;
            }
            """, code);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AbstractCallsThroughReassignedLocalsKeepInstanceDispatch(bool writeMeter, bool conditional)
    {
        var (contract, slot, _) = WritingSlot();
        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(contract);
        var local = f.Local("value", UnknownType.Instance);
        var write = Run(Assign(local, Fresh(writeMeter ? meter : other)));
        Statement update = conditional ? f.If(HandBuiltModel.Block(write)) : write;
        var body = HandBuiltModel.Block(Declare(local, Fresh(meter)), update, PatternDispatch(Ref(local), contract, slot));
        f.Sink.MethodsList.Add(f.Function("Run", body));

        AssertSlotUse(f.Sink.MethodsList[^1], "view.Bump();");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbstractCallsThroughErasedParametersKeepInstanceDispatch(bool passMeter)
    {
        var (contract, slot, _) = WritingSlot();
        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(contract);
        var ignored = new Parameter("item", UnknownType.Instance);
        var examined = new Parameter("item", UnknownType.Instance);
        var hold = f.Function("Hold", HandBuiltModel.Block(), ignored);
        var use = f.Function("Use", HandBuiltModel.Block(PatternDispatch(Ref(examined), contract, slot)), examined);
        var body = HandBuiltModel.Block(Run(f.Call(hold, Fresh(meter))), Run(f.Call(use, Fresh(passMeter ? meter : other))));
        f.Sink.MethodsList.AddRange([hold, use, f.Function("Run", body)]);

        AssertSlotUse(use, "view.Bump();");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbstractCallsThroughErasedReturnsKeepInstanceDispatch(bool examineMeter)
    {
        var (contract, slot, _) = WritingSlot();
        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(contract);
        var erased = UnknownType.Instance;
        var item = new Parameter("item", erased);
        var echo = new Method("Echo", erased, [item], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(Return(Ref(item))),
        };
        var first = f.Local("first", erased);
        var second = f.Local("second", erased);
        var body = HandBuiltModel.Block(Declare(first, f.Call(echo, Fresh(meter))), Declare(second, f.Call(echo, Fresh(other))),
            PatternDispatch(Ref(examineMeter ? first : second), contract, slot));
        f.Sink.MethodsList.AddRange([echo, f.Function("Run", body)]);

        AssertSlotUse(f.Sink.MethodsList[^1], "view.Bump();");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AbstractCallsThroughOverwrittenParametersKeepInstanceDispatch(bool conditional)
    {
        var (contract, slot, _) = WritingSlot();
        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(contract);
        var parameter = new Parameter("item", UnknownType.Instance);
        var item = Ref(parameter).Local;
        var replace = Run(Assign(item, Fresh(other)));
        Statement update = conditional ? f.If(HandBuiltModel.Block(replace)) : replace;
        var use = f.Function("Use", HandBuiltModel.Block(update, PatternDispatch(Ref(item), contract, slot)), parameter);
        f.Sink.MethodsList.AddRange([use, f.Function("Run", HandBuiltModel.Block(Run(f.Call(use, Fresh(meter)))))]);

        AssertSlotUse(use, "view.Bump();");
    }

    [Fact]
    public void InheritedWritingAnswerKeepsTheOrdinaryConversion()
    {
        var (contract, _, _) = WritingSlot();
        var child = HandBuiltModel.Struct("Child");
        child.BaseType = meter;
        f.Model.Model.SelfAssembly!.CompilationUnits.Single().Types.Add(child);
        var source = new LocalReferenceExpression(HandBuiltModel.Node(37), f.Local("source", child));
        var body = HandBuiltModel.Block(Declare(f.Local("view", contract), source));
        f.Sink.MethodsList.Add(f.Function("Run", body));

        AssertSlotUse(f.Sink.MethodsList[^1], "view = source;");
    }

    [Fact]
    public void AnAwaitOnAComputedReceiverInAHoleBindsItsTaskOnce()
    {
        var reader = new Method("Read", f.Int32, [], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Return(f.Call(f.Risky))),
        };
        meter.MethodsList.Add(reader);
        var node = HandBuiltModel.Node();
        var optional = f.Model.Interner.GetOrCreateUnionType([meter, f.Void]);
        var receiver = new CoalesceExpression(node, Ref(f.Local("maybe", optional)), Ref(f.Local("m", meter)), meter);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, receiver, "Read", f.Int32), [], f.Int32, reader, []);
        var text = new InterpolatedStringExpression(node, [new InterpolatedStringHole(call)], f.Model.Type("String"));
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        BodyEmitter.EmitExpression(text, writer, diagnostics);

        Assert.Matches(@"\(maybe \?\? m\)\.Read\(\) switch \{ var (\w+) => await \1 \}", Result());
    }

    [Fact]
    public void AnInstanceInitializerCannotAwaitAnOrdinaryPromotedMethod()
    {
        var call = f.Call(f.Risky);
        f.Box.FieldsList.Add(new Field("Second", f.Int32, default, default) { DeclaringType = f.Box, Initializer = call });
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        Assert.True(AsyncMemberUses.Refused(f.Model.Model, diagnostics));

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncMemberPosition.Number, diagnostic.Number);
        Assert.Equal(new EnumValue("a synchronous initializer"), diagnostic.Arguments[0]);
        Assert.Equal(call.Node.Span.Start, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void TheAwaitedFactoryNamesItsTypeFromTheGlobalNamespace()
    {
        meter.Assembly = f.Model.Model.SelfAssembly!;
        var constructor = new Constructor("Meter", meter, [new Parameter("n", f.Int32)], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))),
        };
        meter.ConstructorsList.Add(constructor);
        var creation = new NewExpression(HandBuiltModel.Node(), meter, [Number(1)], constructor, [], [f.Int32]);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        BodyEmitter.EmitExpression(creation, writer, diagnostics);

        Assert.Equal("await Probe.Meter.__Create_Meter_0(1)", Result());
    }

    [Fact]
    public void ARefusedResumedAliasReportsOnlyItsDeclaration()
    {
        var local = f.Local("m", meter);
        var alias = new LocalVariable("r", meter) { IsRef = true };
        var bump = new Method("Bump", f.Void, [], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))),
        };
        meter.MethodsList.Add(bump);
        var node = HandBuiltModel.Node(44);
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Ref(alias), bump.Name, f.Void), [], f.Void, bump, []);
        var declaration = new LocalReferenceExpression(HandBuiltModel.Node(17), local);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Declare(local, Fresh(meter)), Declare(alias, declaration), Run(call), Return(Ref(alias))), writer, diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.LentLocationInAsync.Number, diagnostic.Number);
        Assert.Equal(17, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    private (AbstractType Contract, Method Slot, Method Implementation) WritingSlot()
    {
        var contract = new AbstractType("IBump", "", meter.Scope, null, null);
        var slot = new Method("Bump", f.Void, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        meter.BaseAbstractTypes.Add(contract);
        var implementation = new Method("Bump", f.Void, [], default)
        {
            DeclaringType = meter,
            Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))),
        };
        meter.MethodsList.Add(implementation);
        return (contract, slot, implementation);
    }

    private IfStatement PatternDispatch(Expression source, AbstractType contract, Method slot)
    {
        var binding = f.Local("view", contract);
        var pattern = new TypeTestPattern(HandBuiltModel.Node(37), contract, binding);
        var test = new IsPatternExpression(source.Node, source, pattern, f.Model.Type("Boolean"));
        var receiver = new MemberAccessExpression(source.Node, Ref(binding), slot.Name, f.Void);
        var call = new InvocationExpression(source.Node, receiver, [], f.Void, slot, []);
        return new IfStatement(test, HandBuiltModel.Block(Run(call)), null);
    }

    private void AssertSlotUse(Method use, string expected)
    {
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        BodyEmitter.EmitMethodBody(use, use.Body!, writer, diagnostics, owner: f.Sink);
        Assert.Contains(expected, Result());
    }

    private Indexer MixedIndexer()
    {
        var item = new Indexer(f.Int32, [new Parameter("index", f.Int32)], default)
        {
            DeclaringType = meter,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(Return(Ref(count))) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Store(count, f.Call(f.Risky)))) },
        };
        meter.IndexersList.Add(item);
        return item;
    }

    private string Result()
    {
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static Parameter ByRef(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
    }

    private Expression Number(long value)
    {
        return HandBuiltModel.Literal(f.Int32, value);
    }

    private Expression Add(Expression left, Expression right)
    {
        return new BinaryExpression(left.Node, left, BinaryOperatorKind.Add, right, f.Int32);
    }
}