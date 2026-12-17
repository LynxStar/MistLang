using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed class AsyncStructReceiverTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePreparedWriteFactDeterminesStorageForTheEmittedSignature(bool writes)
    {
        var f = new LifetimeFragments();
        var receiver = HandBuiltModel.OwnedStruct("Gauge");
        var declaration = new Method("Read", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = receiver,
            Body = HandBuiltModel.Block(),
        };
        var closing = new Method("Read", f.Int32, [], default) { SourceDeclaration = declaration, DeclaringType = receiver };
        using var signatures = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool> { [(declaration, receiver)] = writes });

        Assert.Equal(writes, AsyncStructReceiver.NeedsCell(closing));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCalledMembersWriteDeterminesWhetherThisNeedsStorage(bool writes)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var count = type.FieldsList.Single();
        var called = new Method("Step", f.Int32, [], default)
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(writes ? Store(count, HandBuiltModel.Literal(f.Int32, 6L)) : Ref(count))),
        };
        var target = new MethodReferenceExpression(HandBuiltModel.Node(), called);
        var method = new Method("Later", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(new InvocationExpression(HandBuiltModel.Node(), target, [], f.Int32, called, []))),
        };

        using var signatures = Plan(f, type, called, method);

        Assert.Equal(writes, AsyncStructReceiver.NeedsCell(method));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void PlanningLooksThroughAReceiverLentToABorrowedParameter(bool writes)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        type.Modifiers = type.Modifiers with { IsOwned = true };
        var count = type.FieldsList.Single();
        var formal = Owned("value", type, OwnershipKind.Borrowed);
        var node = HandBuiltModel.Node();
        var field = new MemberAccessExpression(node, Ref(formal), count.Name, f.Int32, member: new FieldResult(count, type, []));
        var callee = new Method("Observe", f.Int32, [formal], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(writes ? new AssignmentExpression(node, field, HandBuiltModel.Literal(f.Int32, 6L), f.Int32) : field)),
        };
        var method = new Method("Read", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = HandBuiltModel.Block(Return(f.Call(callee, new ThisExpression(node, type)))),
        };
        using var signatures = Plan(f, type, callee, method);

        Assert.Equal(writes, AsyncStructReceiver.NeedsCell(method));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultUsesTheStructsImplementationToDecideWhetherItWrites(bool writes)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var (peek, later) = CallsDefault(f, type, writes);
        using var signatures = Plan(f, type, later);

        Assert.Equal(writes, AsyncStructReceiver.RequiresLocation(peek, type));
        Assert.Equal(writes, AsyncStructReceiver.NeedsCell(later));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AReaderReachedThroughADefaultKeepsItsFieldReceiver()
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var (_, later) = CallsDefault(f, type, writes: false);
        using var signatures = Plan(f, type, later);
        var field = new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("holder", f.Box)), "Meter", type);
        var call = CallOn(field, later);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Run(call)), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("holder.Meter.Later()", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ARefParameterKeepsReadsOfAnAliasedReceiverLive(bool byRef, bool readOnly)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var other = new Parameter("other", type, new ParameterModifier(readOnly, byRef, OwnershipKind.Unrestricted));
        var method = new Method("Read", f.Int32, [other], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(Ref(type.FieldsList.Single()))),
        };

        Assert.Equal(byRef, AsyncStructReceiver.NeedsCell(method));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AStackOnlyReceiverCannotSupplyTheCellOfAnAsyncRefSignature()
    {
        var f = new LifetimeFragments();
        var parameter = new Parameter("n", f.Int32, new ParameterModifier(false, true, OwnershipKind.Unrestricted));
        var method = new Method("Read", f.Int32, [parameter], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = f.Lease,
            Body = HandBuiltModel.Block(Return(Ref(parameter))),
        };

        Assert.Equal("the receiver is restricted to the stack", AsyncStructReceiver.DeclarationRefusal(method, f.Lease));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void PassingTheReceiverAsARefArgumentPassesTheSameStorageTwice()
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var other = new Parameter("other", type, new ParameterModifier(false, true, OwnershipKind.Unrestricted));
        var method = new Method("Update", f.Int32, [other], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), Ref(other), Fresh(type), type)), Return(Ref(type.FieldsList.Single()))),
        };
        var local = f.Local("m", type);
        var body = HandBuiltModel.Block(Declare(local, Fresh(type)), Run(CallOn(Ref(local), method, Ref(local))));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("Meter.Update(m, m)", emitted, StringComparison.Ordinal);
        Assert.Contains("other.Value = new Meter()", emitted, StringComparison.Ordinal);
        Assert.Contains("return @this.Value.Count;", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAsyncStructCallBindsInferredOperandsInOrderAndPassesTheReceiverCell(bool temporaryReceiver)
    {
        var slots = new HandBuiltSlots();
        var box = HandBuiltSlots.Generic(HandBuiltModel.Class("Box<>"), "N", slots.Int);
        TypeParameterDomainResolver.ProjectValues(box);
        var node = HandBuiltModel.Node();
        var meter = HandBuiltModel.Struct("Meter");
        var hits = new Field("Hits", slots.Int, OwnershipKind.Unrestricted, default) { DeclaringType = meter };
        meter.FieldsList.Add(hits);
        var n = slots.Dependent("N");
        var read = new Method("Read", slots.Int, [new Parameter("tag", slots.Int), new Parameter("b", slots.Closed(box, n))], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = meter,
            Scope = meter.Scope,
            Body = HandBuiltModel.Block(Run(Store(hits, HandBuiltModel.Literal(slots.Int, 1L)))),
        };
        read.TypeParametersList.Add(n);
        n.DeclaringMethod = read;

        var pick = new Method("Pick", meter, [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null) };
        var mark = new Method("Mark", slots.Int, [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null) };
        var make = new Method("Make", slots.Closed(box, UnknownType.Instance), [], new MemberModifiers { IsStatic = true }) { Scope = new Scope(null) };
        var argument = callStatic(make);
        var slotRead = new MemberAccessExpression(node, argument, "N", slots.Int, member: new TypeResult(box.TypeParametersList[0]));
        var inferred = new SlotCapture("Make().N", slots.Int, slots.Int, slotRead, 9);
        var local = new LocalVariable("m", meter);
        Expression receiver = temporaryReceiver ? callStatic(pick) : Ref(local);
        var callee = new MemberAccessExpression(node, receiver, read.Name, read.ReturnType, [inferred.Value]);
        var call = new InvocationExpression(node, callee, [callStatic(mark), argument], read.ReturnType, read, [slots.Int, slots.Closed(box, inferred.Value)]);
        using var signatures = RequiresCell(read, meter);
        using var routes = SlotRoutes.Enter([n, box.TypeParametersList[0]]);

        var result = Return(call);
        var body = temporaryReceiver ? HandBuiltModel.Block(result) : HandBuiltModel.Block(Declare(local, callStatic(pick)), result);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim());
        if(temporaryReceiver)
        {
            Assert.Equal(
                ["return (Pick() switch { var __e1 => (((int)(Mark())) switch { var __e2 => (((Probe.Box)(Make())) switch { var __e3 => "
                    + "Meter.Read(new System.Runtime.CompilerServices.StrongBox<Meter>(__e1), __e3.__N, __e2, __e3) }) }) });"],
                emitted);
            return;
        }

        Assert.Equal(
            ["var m = new System.Runtime.CompilerServices.StrongBox<Meter>();", "m.Value = Pick();",
                "return (((int)(Mark())) switch { var __e1 => (((Probe.Box)(Make())) switch { var __e2 => Meter.Read(m, __e2.__N, __e1, __e2) }) });"],
            emitted);

        InvocationExpression callStatic(Method method)
        {
            return new InvocationExpression(node, new MethodReferenceExpression(node, method), [], method.ReturnType, method, []);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("local", true)]
    [InlineData("parameter", true)]
    [InlineData("ref alias", true)]
    [InlineData("ref return", true)]
    [InlineData("array element", true)]
    [InlineData("field of array element", true)]
    [InlineData("local field path", true)]
    [InlineData("object field path", true)]
    [InlineData("identity as", true)]
    [InlineData("temporary field path", false)]
    [InlineData("explicit cast", false)]
    [InlineData("replace", false)]
    [InlineData("switch", false)]
    [InlineData("coalesce", false)]
    [InlineData("assignment", false)]
    [InlineData("compound", false)]
    public void OnlyReceiversNamingStorageUseTheCallersLocation(string form, bool hasLocation)
    {
        var f = new LifetimeFragments();
        var node = HandBuiltModel.Node();
        var type = Meter(f);
        var local = Ref(f.Local("m", type));
        var wrapper = HandBuiltModel.Struct("Wrapper");
        var inner = HandBuiltModel.Struct("Inner");
        var array = f.Model.Interner.GetOrCreateConstructedType(f.Model.Type("Array<,>"), [wrapper, f.Model.Interner.GetOrCreateUnknownValue(f.Int32)]);
        var element = new IndexExpression(node, Ref(f.Local("items", array)), HandBuiltModel.Literal(f.Int32, 0L), wrapper);
        var receiver = form switch
        {
            "local" => local,
            "parameter" => Ref(new Parameter("m", type)),
            "ref alias" => Ref(new LocalVariable("alias", type) { IsRef = true }),
            "ref return" => f.Call(new Method("Ref", type, [], new MemberModifiers { IsStatic = true, IsRef = true })),
            "array element" => element,
            "field of array element" => FieldOf(element, "M", type),
            "local field path" => FieldOf(FieldOf(Ref(f.Local("w", wrapper)), "Inner", inner), "M", type),
            "object field path" => FieldOf(FieldOf(Fresh(f.Box), "Inner", inner), "M", type),
            "temporary field path" => FieldOf(FieldOf(Fresh(wrapper), "Inner", inner), "M", type),
            "identity as" => new AsExpression(node, local, type, AsConversionKind.Identity, null, type),
            "explicit cast" => new CastExpression(node, local, type, [], type),
            "replace" => new ReplaceExpression(node, local, Fresh(type), type),
            _ => ComputedReceiver(form, f, type),
        };

        Assert.Equal(hasLocation, AsyncReceiverStorage.Location(receiver) is not null);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnInlineFieldCannotDuplicateAnAffineValue()
    {
        var meter = HandBuiltModel.Struct("Meter");
        meter.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        var field = FieldOf(Fresh(HandBuiltModel.Struct("Wrapper")), "M", meter);

        Assert.NotNull(AsyncReceiverStorage.CopyRefusal(field));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void APrivateCellCannotCopyAFieldFromAHeldTemporary()
    {
        var owner = Fresh(HandBuiltModel.Struct("Wrapper"));
        var field = FieldOf(owner, "M", HandBuiltModel.Struct("Meter"));
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        _ = LifetimeLowering.Hold(owner, new CSharpWriter());

        Assert.NotNull(AsyncReceiverStorage.CopyRefusal(field));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnAssignmentResultCannotDuplicateAnAffineSlot()
    {
        var type = HandBuiltModel.Struct("Meter");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Affine };
        var local = new LocalVariable("m", type);

        Assert.NotNull(AsyncReceiverStorage.CopyRefusal(Assign(local, Fresh(type))));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ASelectedValueCannotCopyAHeldLoanIntoATemporaryCell()
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var choice = (CoalesceExpression)ComputedReceiver("coalesce", f, type);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        _ = LifetimeLowering.Hold(choice.Right, new CSharpWriter());

        Assert.NotNull(AsyncReceiverStorage.CopyRefusal(choice));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void MutatingASwitchResultDoesNotWriteTheStructItWasReadFrom()
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var node = HandBuiltModel.Node();
        var arm = new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, new ThisExpression(node, type));
        var value = new SwitchExpression(node, f.Condition(), [arm], type);
        var bump = new Method("Bump", f.Void, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Run(Store(type.FieldsList.Single(), HandBuiltModel.Literal(f.Int32, 6L)))),
        };
        var outer = new Method("OnValue", f.Void, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Run(CallOn(value, bump))),
        };

        using var signatures = Plan(f, type, bump, outer);

        Assert.False(AsyncStructReceiver.NeedsCell(outer));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("factory", "Sink.Make()")]
    [InlineData("inline field", "Sink.MakeWrapper().M")]
    [InlineData("default", "Meter.__CreateDefault()")]
    [InlineData("conversion", "((Meter)(5))")]
    [InlineData("switch", "flag switch { var _ => m }")]
    [InlineData("coalesce", "maybe ?? m")]
    [InlineData("assignment", "m = new Meter()")]
    [InlineData("compound", "m += 1")]
    public void AValueReceiverInitializesATemporaryCell(string form, string initialValue)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var factory = new Method("Make", type, [], new MemberModifiers { IsStatic = true });
        var method = new Method("Change", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Run(Store(type.FieldsList.Single(), HandBuiltModel.Literal(f.Int32, 6L)))),
        };
        using var signatures = RequiresCell(method, type);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        var node = HandBuiltModel.Node();
        var conversion = HandBuiltModel.Conversion(type, f.Int32, type, isImplicit: false);
        var receiver = form switch
        {
            "default" => new DefaultExpression(node, type),
            "conversion" => new CastExpression(node, HandBuiltModel.Literal(f.Int32, 5L), type, [new ConversionFunction(conversion, f.Int32, type)], type),
            "factory" => f.Call(factory),
            "inline field" => FieldOf(f.Call(new Method("MakeWrapper", HandBuiltModel.Struct("Wrapper"), [], new MemberModifiers { IsStatic = true })), "M", type),
            _ => ComputedReceiver(form, f, type),
        };
        BodyEmitter.EmitBlock(HandBuiltModel.Block(Run(CallOn(receiver, method))), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"StrongBox<Meter>({initialValue})", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(SubstructuralDiscipline.None, true, false)]
    [InlineData(SubstructuralDiscipline.None, true, true)]
    [InlineData(SubstructuralDiscipline.Linear, false, false)]
    public void TheAsyncBodyOperatesOnTheCallersStruct(SubstructuralDiscipline discipline, bool promoted, bool owned)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", discipline);
        type.Modifiers = type.Modifiers with { IsOwned = owned };
        var method = new Method("Bump", f.Int32, [], new MemberModifiers { IsAsync = !promoted })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(Store(type.FieldsList.Single(), HandBuiltModel.Literal(f.Int32, 6L)))),
        };
        if(promoted)
        {
            f.Model.Model.TaskDrops.RecordDrop(method);
        }

        var local = f.Local("m", type, OwnershipKind.Owned);
        var member = new MemberAccessExpression(HandBuiltModel.Node(), Ref(local), method.Name, method.ReturnType);
        var call = new InvocationExpression(HandBuiltModel.Node(), member, [], method.ReturnType, method, []);
        var body = HandBuiltModel.Block(Declare(local, Fresh(type)), Run(call), Return(f.Count(local)));
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = RequiresCell(method, type);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var carrier = owned ? "MistAsyncLoan" : "StrongBox";
        Assert.Contains($"{carrier}<Value> @this)", emitted, StringComparison.Ordinal);
        Assert.Contains("@this.Value.Count = 6", emitted, StringComparison.Ordinal);
        Assert.Contains("Value.Bump(m)", emitted, StringComparison.Ordinal);
        Assert.Contains("return m.Value.Count;", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void RefParametersReadTheSameCellPassedAtTheCall(bool readOnly)
    {
        var f = new LifetimeFragments();
        var parameter = new Parameter("p", f.Int32, new ParameterModifier(readOnly, true, OwnershipKind.Unrestricted, readOnly ? ByRefDirection.In : ByRefDirection.Ref));
        var method = new Method("Read", f.Int32, [parameter], new MemberModifiers { IsAsync = true, IsStatic = true })
        {
            Body = HandBuiltModel.Block(Return(Ref(parameter))),
        };
        var local = f.Local("n", f.Int32);
        var body = HandBuiltModel.Block(Declare(local, HandBuiltModel.Literal(f.Int32, 4L)), Run(f.Call(method, Ref(local))));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("StrongBox<int> p)", emitted, StringComparison.Ordinal);
        Assert.Contains("return p.Value;", emitted, StringComparison.Ordinal);
        Assert.Contains("Read(n)", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("conditional", "the conditional receiver selects a value inside optional storage")]
    [InlineData("parameter", "the parameter has no storage cell")]
    [InlineData("field", "this expression does not name a location carried in a storage cell")]
    [InlineData("ref return", "this expression does not name a location carried in a storage cell")]
    [InlineData("element", "this expression does not name a location carried in a storage cell")]
    [InlineData("alias", "the local is a lease or ref alias, not its own storage")]
    public void AReceiverWithoutItsOwnCellIsRefusedAtTheCall(string form, string reason)
    {
        var f = new LifetimeFragments();
        var type = Meter(f);
        var method = new Method("Change", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Run(Store(type.FieldsList.Single(), HandBuiltModel.Literal(f.Int32, 6L)))),
        };
        var node = HandBuiltModel.Node();
        Expression target = form switch
        {
            "parameter" => Ref(new Parameter("m", type)),
            "conditional" => Ref(f.Local("m", type)),
            "field" => FieldOf(Ref(f.Local("h", f.Box)), "Meter", type),
            "ref return" => f.Call(new Method("GetRef", type, [], new MemberModifiers { IsStatic = true, IsRef = true })),
            "element" => new IndexExpression(node, Ref(f.Local("a")), HandBuiltModel.Literal(f.Int32, 0L), type),
            _ => Ref(new LocalVariable("alias", type) { IsRef = true }),
        };
        var call = new InvocationExpression(node, new MemberAccessExpression(node, target, method.Name, f.Int32, isConditional: form == "conditional"), [], f.Int32, method, []);
        var diagnostics = new DiagnosticBag();
        using var signatures = RequiresCell(method, type);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Run(call)), new CSharpWriter(), diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
        Assert.Equal(new EnumValue(reason), diagnostic.Arguments[1]);
    }

    private static IDisposable Plan(LifetimeFragments f, StructType type, params Method[] methods)
    {
        var unit = new CompilationUnit { SourcePath = "meter.mist" };
        unit.Types.Add(type);
        f.Model.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        type.MethodsList.AddRange(methods);
        return AsyncReceiverSignatures.Enter(f.Model.Model);
    }

    private static IDisposable RequiresCell(Method method, StructType type)
    {
        return AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool> { [(method, type)] = true });
    }

    private static MemberAccessExpression FieldOf(Expression owner, string name, IMistType type)
    {
        var declaring = (ConcreteType)owner.Type;
        var field = new Field(name, type, OwnershipKind.Unrestricted, default) { DeclaringType = declaring };
        declaring.FieldsList.Add(field);
        return new MemberAccessExpression(HandBuiltModel.Node(), owner, name, type, member: new FieldResult(field, declaring, []));
    }

    private static Expression ComputedReceiver(string form, LifetimeFragments f, StructType type)
    {
        var node = HandBuiltModel.Node();
        var local = new LocalVariable("m", type);
        return form switch
        {
            "switch" => new SwitchExpression(node, f.Condition(),
                [new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(local))], type),
            "coalesce" => new CoalesceExpression(node, Ref(new LocalVariable("maybe", new UnionType([type, f.Void]))), Ref(local), type),
            "assignment" => Assign(local, Fresh(type)),
            "compound" => new CompoundAssignmentExpression(node, Ref(local), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1L), type,
                new Operator(OperatorKind.Plus, type, [new Parameter("m", type), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true })
                {
                    DeclaringType = type,
                }, IncrementForm.None),
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
    }

    private static StructType Meter(LifetimeFragments f)
    {
        var meter = HandBuiltModel.Struct("Meter");
        meter.FieldsList.Add(new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = meter });
        return meter;
    }

    private static InvocationExpression CallOn(Expression receiver, Method method, params Expression[] arguments)
    {
        var node = HandBuiltModel.Node();
        var member = new MemberAccessExpression(node, receiver, method.Name, method.ReturnType);
        return new InvocationExpression(node, member, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static (Method Peek, Method Later) CallsDefault(LifetimeFragments f, StructType type, bool writes)
    {
        var contract = new AbstractType("ICounter", "Probe", new Scope(null), null, null);
        type.BaseAbstractTypes.Add(contract);
        var slot = new Method("Step", f.Int32, [], default) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var count = type.FieldsList.Single();
        type.MethodsList.Add(new Method("Step", f.Int32, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(writes ? Store(count, HandBuiltModel.Literal(f.Int32, 6L)) : Ref(count))),
        });
        var target = new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), contract), slot.Name, f.Int32);
        var peek = new Method("Peek", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = contract,
            Body = HandBuiltModel.Block(Return(new InvocationExpression(HandBuiltModel.Node(), target, [], f.Int32, slot, []))),
        };

        contract.MethodsList.Add(peek);
        var later = new Method("Later", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(Return(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [], f.Int32, peek, []))),
        };
        return (peek, later);
    }
}