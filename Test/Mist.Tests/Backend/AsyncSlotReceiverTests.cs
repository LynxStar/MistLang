using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

public sealed class AsyncSlotReceiverTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false, MistAssemblyKind.Self, true)]
    [InlineData(true, false, MistAssemblyKind.Ambient, false)]
    [InlineData(true, true, MistAssemblyKind.Self, false)]
    [InlineData(false, false, MistAssemblyKind.Self, false)]
    public void OnlyEmittedAsyncInstanceSlotsCanAcceptAReceiverCell(bool asynchronous, bool isStatic, MistAssemblyKind assembly, bool expected)
    {
        var built = new HandBuiltModel();
        var contract = Contract(assembly);
        var slot = new Method("Bump", built.Type("Int32"), [], new MemberModifiers { IsAsync = asynchronous, IsStatic = isStatic })
        {
            DeclaringType = contract,
        };

        Assert.Equal(expected, ReferenceEquals(slot, AsyncSlotReceiver.Slot(slot)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(null, "IBump", null, "IBump")]
    [InlineData("X", "X", null, "IBump<X>")]
    [InlineData(null, "TArg", "IBump", "IBump")]
    [InlineData("X", "TArg", "X", "IBump<X>")]
    public void AReceiverConstraintUsesTheAbstractsOwnType(
        string? ownerParameter, string methodParameter, string? associatedType, string expectedConstraint)
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var contract = Contract(MistAssemblyKind.Self, ownerParameter is null ? "IBump" : "IBump<>");
        if(ownerParameter is not null)
        {
            contract.TypeParametersList.Add(new TypeParameter(ownerParameter, 0, new Scope(contract.Scope), contract));
        }

        var parameter = new TypeParameter(methodParameter, 0, new Scope(contract.Scope), null);
        var forwarded = "ǀMethodType0";
        if(associatedType is not null)
        {
            var constraint = Contract(MistAssemblyKind.Self, "IArg");
            constraint.TypeSlotsList.Add(new TypeSlot(associatedType, 0, new Scope(constraint.Scope), constraint));
            parameter.ConstraintsList.Add(new TypeConstraint(constraint));
            forwarded += ", ǀMethodType1";
        }

        var slot = new Method("Bump", task, [new Parameter("value", parameter)], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = contract,
            TypeParametersList = { parameter },
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        AsyncSlotReceiver.EmitContract(slot, contract, writer, diagnostics);

        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"{AsyncSlotReceiver.Name(slot)}<ǀReceiver, {forwarded}>("
            + "MistAsyncLoan<ǀReceiver> ǀcell, ǀMethodType0 value)", emitted);
        Assert.Contains($"where ǀReceiver : {expectedConstraint}{Environment.NewLine}", emitted);
        Assert.Contains($"=> ǀcell.Value!.Bump<{forwarded}>(value);", emitted);
        if(associatedType is not null)
        {
            Assert.Contains("where ǀMethodType0 : Probe.IArg<ǀMethodType1>", emitted);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstrainedCallPassesItsExistingCellToTheWritingAnswer(bool callerHasCell)
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var contract = Contract(MistAssemblyKind.Self);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
        var slot = new Method("Bump", task, [], modifiers) { DeclaringType = contract };
        contract.MethodsList.Add(slot);
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        gauge.BaseAbstractTypes.Add(contract);
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(count);
        gauge.MethodsList.Add(new Method("Bump", task, [], modifiers)
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(Return(Store(count, HandBuiltModel.Literal(f.Int32, 310L)))),
        });

        var node = HandBuiltModel.Node();
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.Add(new TypeConstraint(contract));
        type.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var borrower = Owned("value", type, OwnershipKind.Borrowed);
        var access = new MemberAccessExpression(node, Ref(borrower), slot.Name, task);
        var call = new InvocationExpression(node, access, [], task, slot, []);
        var body = HandBuiltModel.Block(Return(call));
        var caller = new Method("Later", task, [borrower], modifiers with { IsAsync = callerHasCell, IsStatic = true })
        {
            Body = body,
            TypeParametersList = { type },
        };

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        var unit = new CompilationUnit { SourcePath = "gauge.mist" };
        unit.Types.Add(gauge);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        AsyncSlotReceiver.EmitContract(slot, contract, writer, diagnostics);
        AsyncSlotReceiver.EmitAnswers(gauge, writer, diagnostics, ref anyEmitted);
        BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);

        var name = AsyncSlotReceiver.Name(slot);
        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"static virtual System.Threading.Tasks.Task<int> {name}<ǀReceiver>(MistAsyncLoan<ǀReceiver> ǀcell)", emitted);
        Assert.Contains("=> ǀcell.Value!.Bump();", emitted);
        Assert.Contains($"Probe.IBump.{name}<ǀReceiver>", emitted);
        Assert.Contains("=> Gauge.Bump(((MistAsyncLoan<Gauge>)(object)ǀcell));", emitted);
        Assert.Contains(callerHasCell ? $"return T.{name}<T>(value);" : "return value.Bump();", emitted);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ACompetingDefaultThatWritesItsReceiver_RunsOnTheConstrainedCallersCell(bool writes, bool handsOutReceiver)
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var gauge = HandBuiltModel.Struct("Gauge");
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, modifiers) { DeclaringType = gauge };
        gauge.FieldsList.Add(count);
        gauge.MethodsList.Add(new Method("Next", f.Int32, [], modifiers)
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(Return(writes ? Store(count, HandBuiltModel.Literal(f.Int32, 310L)) : Ref(count))),
        });
        var slot = declare("IBump");
        _ = declare("IRival");

        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.Add(new TypeConstraint((AbstractType)slot.DeclaringType!));
        var value = new Parameter("value", type);
        var call = callOn(Ref(value), slot, task);
        var body = HandBuiltModel.Block(Run(call), Return(call));
        var caller = new Method("Later", task, [value], modifiers with { IsAsync = true, IsStatic = true }) { Body = body, TypeParametersList = { type } };
        var unit = new CompilationUnit { SourcePath = "gauge.mist" };
        unit.Types.Add(gauge);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        TypeEmitter.Emit(gauge, ConstraintClosureMap.Build(f.Model.Model, diagnostics), f.Model.Model.VariadicUses,
            writer, diagnostics, ref anyEmitted);
        BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);

        var name = AsyncSlotReceiver.Name(slot);
        var emitted = string.Join("\n", writer.ToString().Split('\n').Select(line => line.Trim()));
        Assert.Empty(diagnostics.ToImmutableArray());
        var restated = IdentifierSpelling.Generated("__mistDefault", "Cell0");
        var runsOnCell = writes && !handsOutReceiver;
        Assert.Equal(runsOnCell, emitted.Contains($"private static async System.Threading.Tasks.Task<int> {restated}(System.Runtime.CompilerServices.StrongBox<Gauge> @this)\n{{\n"
            + "return @this.Value.Next();\n}", StringComparison.Ordinal));
        Assert.Equal(runsOnCell, emitted.Contains($"Probe.IBump.{name}<ǀReceiver>(MistAsyncLoan<ǀReceiver> ǀcell)\n"
            + $"=> Gauge.{restated}(((MistAsyncLoan<Gauge>)(object)ǀcell).NativeCell);", StringComparison.Ordinal));
        var cells = Regex.Matches(emitted, $@"T\.{name}<T>\((\w+)\)").Select(call => call.Groups[1].Value).ToArray();
        Assert.Equal(writes ? 2 : 0, cells.Length);
        Assert.Equal(writes ? 1 : 0, cells.Distinct().Count(cell => emitted.Contains($"var {cell} = new System.Runtime.CompilerServices.StrongBox<T>(value);", StringComparison.Ordinal)));

        Method declare(string contractName)
        {
            var contract = Contract(MistAssemblyKind.Self, contractName);
            var next = new Method("Next", f.Int32, [], modifiers) { DeclaringType = contract };
            var bump = new Method("Bump", task, [], modifiers with { IsAsync = true })
            {
                DeclaringType = contract,
                Body = handsOutReceiver
                    ? HandBuiltModel.Block(Run(new ThisExpression(HandBuiltModel.Node(), contract)), Return(callOn(new ThisExpression(HandBuiltModel.Node(), contract), next, f.Int32)))
                    : HandBuiltModel.Block(Return(callOn(new ThisExpression(HandBuiltModel.Node(), contract), next, f.Int32))),
            };
            contract.MethodsList.AddRange([next, bump]);
            gauge.BaseAbstractTypes.Add(contract);
            return bump;
        }

        static InvocationExpression callOn(Expression receiver, Method method, IMistType result)
        {
            return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, result),
                [], result, method, []);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstrainedCall_SelectsAClassReceiverBeforeAnArgumentCanAssignTheCallersVariable(bool hasArgument)
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
        var contract = Contract(MistAssemblyKind.Self);
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.Add(new TypeConstraint(contract));
        var slot = new Method("Bump", task, hasArgument ? [new Parameter("next", contract)] : [], modifiers) { DeclaringType = contract };
        var (value, other) = (new Parameter("value", type), new Parameter("other", type));
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Ref(value), slot.Name, task),
            hasArgument ? [new AssignmentExpression(node, Ref(value), Ref(other), type)] : [], task, slot, hasArgument ? [contract] : []);
        var body = HandBuiltModel.Block(Return(call));
        var caller = new Method("Later", task, [value, other], modifiers with { IsStatic = true }) { Body = body, TypeParametersList = { type } };
        var (writer, runtime, diagnostics) = (new CSharpWriter(), new CSharpWriter(), new DiagnosticBag());
        using var signatures = AsyncReceiverSignatures.Enter(new Dictionary<(object, StructType), bool> { [(slot, HandBuiltModel.Struct("Gauge"))] = true });
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);
        AsyncLoanRuntime.Emit(runtime);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = Regex.Match(writer.ToString(), $@"T\.{AsyncSlotReceiver.Name(slot)}<T>\((?<receiver>MistAsyncLoan<T>\.Receiving\((?<cell>\w+)\)|\w+)(?<rest>.*)\);");
        Assert.True(emitted.Success, writer.ToString());
        Assert.Equal(hasArgument, emitted.Groups["cell"].Success);
        Assert.Equal(hasArgument ? $", {emitted.Groups["cell"].Value}.Value = other" : "", emitted.Groups["rest"].Value);
        Assert.Contains("Receiving(MistAsyncLoan<T> receiver) => typeof(T).IsValueType ? receiver : Hold(receiver.Value);", runtime.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExplicitReceiverAnswerPreservesTheNullableSignatureAndTheReceiversOwnType(bool genericOwner)
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
        var contract = Contract(MistAssemblyKind.Self);
        var slot = declare(contract, "X");
        var gauge = HandBuiltModel.OwnedStruct(genericOwner ? "Gauge<>" : "Gauge");
        if(genericOwner)
        {
            gauge.TypeParametersList.Add(new TypeParameter("X", 0, new Scope(gauge.Scope), gauge));
        }

        gauge.BaseAbstractTypes.Add(contract);
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(count);
        _ = declare(gauge, "Y", HandBuiltModel.Block(Return(Store(count, HandBuiltModel.Literal(f.Int32, 310L)))));

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;
        var unit = new CompilationUnit { SourcePath = "gauge.mist" };
        unit.Types.Add(gauge);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        AsyncSlotReceiver.EmitContract(slot, contract, writer, diagnostics);
        AsyncSlotReceiver.EmitAnswers(gauge, writer, diagnostics, ref anyEmitted);

        var name = AsyncSlotReceiver.Name(slot);
        var emitted = writer.ToString();
        var receiver = genericOwner ? "Probe.Gauge<X>" : "Gauge";
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("where ǀMethodType0 : class, new()", emitted);
        Assert.Contains($"Probe.IBump.{name}<ǀReceiver, ǀMethodType0>(MistAsyncLoan<ǀReceiver> ǀcell,"
            + " System.Func<ǀMethodType0> __construct_ǀMethodType0_0, ǀMethodType0? value)"
            + Environment.NewLine + "    where ǀMethodType0 : class" + Environment.NewLine, emitted);
        Assert.Contains($"=> {receiver}.Bump<ǀMethodType0>(((MistAsyncLoan<{receiver}>)(object)ǀcell),"
            + " __construct_ǀMethodType0_0, value);", emitted);

        Method declare(MemberType owner, string parameterName, Block? body = null)
        {
            var parameter = new TypeParameter(parameterName, 0, new Scope(owner.Scope), null);
            parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
            parameter.ConstraintsList.Add(new ConstructorConstraint([]));
            var optional = new UnionType([parameter, f.Void]);
            var method = new Method("Bump", task, [new Parameter("value", optional)], modifiers)
            {
                DeclaringType = owner,
                Body = body,
                TypeParametersList = { parameter },
            };
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADerivedStruct_AnswersTheAsyncSlotItsBaseFillsWithAWritingMethod()
    {
        var f = new LifetimeFragments();
        var task = new ConstructedType(f.Model.Type("Task<>"), [f.Int32]);
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
        var contract = Contract(MistAssemblyKind.Self);
        contract.MethodsList.Add(new Method("Bump", task, [], modifiers) { DeclaringType = contract });
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.BaseAbstractTypes.Add(contract);
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, modifiers with { IsAsync = false }) { DeclaringType = gauge };
        gauge.FieldsList.Add(count);
        gauge.MethodsList.Add(new Method("Bump", task, [], modifiers)
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(Return(Store(count, HandBuiltModel.Literal(f.Int32, 310L)))),
        });
        var dial = HandBuiltModel.Struct("Dial");
        dial.BaseType = gauge;
        var unit = new CompilationUnit { SourcePath = "gauge.mist" };
        unit.Types.AddRange([gauge, dial]);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        TypeEmitter.Emit(dial, ConstraintClosureMap.Build(f.Model.Model, diagnostics), f.Model.Model.VariadicUses,
            writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("struct Dial : Probe.IBump", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("public System.Threading.Tasks.Task<int> Bump()", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("=> Dial.Bump(new System.Runtime.CompilerServices.StrongBox<Dial>(this));", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnAnswerThroughACell_AwaitsTheTaskOfAnErasedSlot()
    {
        var f = new LifetimeFragments();
        var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
        var contract = Contract(MistAssemblyKind.Self);
        var bound = Contract(MistAssemblyKind.Self, "IValue");
        var held = new TypeSlot("Held<>", 0, new Scope(contract.Scope), contract);
        held.TypeParametersList.Add(new TypeParameter("V", 0, held.Scope, held));
        held.ConstraintsList.Add(new TypeConstraint(bound));
        contract.TypeSlotsList.Add(held);
        contract.MethodsList.Add(new Method("Bump", taskOf(new ConstructedType(held, [f.Int32])), [], modifiers) { DeclaringType = contract });
        var gauge = HandBuiltModel.Struct("Gauge");
        gauge.BaseAbstractTypes.Add(contract);
        var crate = new ClassType("Held<>", "Probe", new Scope(gauge.Scope), gauge, null);
        crate.TypeParametersList.Add(new TypeParameter("V", 0, crate.Scope, crate));
        crate.BaseAbstractTypes.Add(bound);
        gauge.NestedTypes.Add(crate);
        var count = new Field("Count", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
        gauge.FieldsList.Add(count);
        gauge.MethodsList.Add(new Method("Bump", taskOf(new ConstructedType(crate, [f.Int32])), [], modifiers)
        {
            DeclaringType = gauge,
            Body = HandBuiltModel.Block(Return(Store(count, HandBuiltModel.Literal(f.Int32, 310L)))),
        });
        var unit = new CompilationUnit { SourcePath = "gauge.mist" };
        unit.Types.Add(gauge);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var signatures = AsyncReceiverSignatures.Enter(f.Model.Model);

        AsyncSlotReceiver.EmitAnswers(gauge, writer, diagnostics, ref anyEmitted);

        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.StartsWith("static async System.Threading.Tasks.Task<Probe.IValue> Probe.IBump.", emitted, StringComparison.Ordinal);
        Assert.Contains("=> await Gauge.Bump(", emitted, StringComparison.Ordinal);

        ConstructedType taskOf(IMistType result)
        {
            return new ConstructedType(f.Model.Type("Task<>"), [result]);
        }
    }

    private static AbstractType Contract(MistAssemblyKind kind, string name = "IBump")
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Assembly = new MistAssembly("Probe", kind) };
    }
}