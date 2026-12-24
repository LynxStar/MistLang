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

[Trait("Tier", "2")]
public sealed class AsyncWrittenSlotTests
{
    [Theory]
    [InlineData("parameter", false)]
    [InlineData("lambda", false)]
    [InlineData("each", false)]
    [InlineData("each", true)]
    public void AConstrainedVariable_IsLentInOneCellToAStructsOwnWritingMember(string shape, bool isReadonly)
    {
        var f = new Fragments(writes: !isReadonly);
        var held = shape == "parameter" ? Ref(new Parameter("value", f.Type)) : Ref(new LocalVariable("value", f.Type));
        var calls = HandBuiltModel.Block(Run(f.Bump(held)), Run(f.Bump(held)));
        var body = shape switch
        {
            "lambda" => HandBuiltModel.Block(Declare(new LocalVariable("run", new FunctionType([f.Type], f.Model.Void)),
                new LambdaExpression(HandBuiltModel.Node(), [held.Local], null, calls, false, new FunctionType([f.Type], f.Model.Void)))),
            "each" => HandBuiltModel.Block(new ForEachStatement(held.Local, Ref(new LocalVariable("items", new ConstructedType(f.Model.Model.Type("Array<,>"), [f.Type]))), calls)),
            _ => calls,
        };

        var emitted = f.Emit(body, held.Local.Parameter is { } parameter ? [parameter] : []);

        var cells = Regex.Matches(emitted, $@"T\.{f.Name}<T>\((\w+)\)").Select(call => call.Groups[1].Value).ToArray();
        Assert.Equal(isReadonly ? 0 : 2, cells.Length);
        Assert.Equal(isReadonly, emitted.Contains("value.Bump()", StringComparison.Ordinal));
        Assert.All(cells, cell => Assert.Contains($"var {cells[0]} = new System.Runtime.CompilerServices.StrongBox<T>(value);", emitted, StringComparison.Ordinal));
        Assert.True(cells.Distinct().Count() <= 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstrainedField_IsLentWhereItLies(bool writes)
    {
        var f = new Fragments(writes);
        var item = new Field("Item", f.Type, OwnershipKind.Unrestricted, default) { DeclaringType = f.Caller };
        f.Caller.FieldsList.Add(item);

        var emitted = f.Emit(HandBuiltModel.Block(Run(f.Bump(Ref(item)))), [], isStatic: false);

        Assert.Equal(writes, emitted.Contains($"T.{f.Name}<T>(new MistAsyncLoan<T>(() => ref this.Item))", StringComparison.Ordinal));
        Assert.Equal(writes, emitted.Contains("=> Gauge.Bump(((MistAsyncLoan<Gauge>)(object)ǀcell));", StringComparison.Ordinal));
        Assert.Equal(!writes, emitted.Contains("Item.Bump()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAbstractsCall_RunsAStructsOwnWritingMemberOnTheBoxItIsHeldIn(bool writes)
    {
        var f = new Fragments(writes);
        var held = new Parameter("held", f.Contract);

        var emitted = f.Emit(HandBuiltModel.Block(Run(f.Bump(Ref(held)))), [held]);

        var boxed = AsyncSlotReceiver.BoxedName(f.Slot);
        Assert.Contains(writes ? $"held.{boxed}()" : "held.Bump()", emitted, StringComparison.Ordinal);
        Assert.Equal(writes, emitted.Contains($"Task<int> {boxed}(){Environment.NewLine}", StringComparison.Ordinal));
        Assert.Equal(writes, emitted.Contains("(object ǀbox)" + Environment.NewLine
            + "    => Gauge.Bump(new MistAsyncLoan<Gauge>(() => ref System.Runtime.CompilerServices.Unsafe.Unbox<Gauge>(ǀbox)));", StringComparison.Ordinal));
    }

    private sealed class Fragments
    {
        private readonly ConstructedType task;
        private readonly StructType gauge = HandBuiltModel.Struct("Gauge");

        public Fragments(bool writes)
        {
            var modifiers = new MemberModifiers { Accessibility = Accessibility.Public, IsAsync = true };
            task = new ConstructedType(Model.Model.Type("Task<>"), [Model.Int32]);
            Contract = new AbstractType("IBump", "Probe", new Scope(null), null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) };
            Slot = new Method("Bump", task, [], modifiers) { DeclaringType = Contract };
            Contract.MethodsList.Add(Slot);
            var count = new Field("Count", Model.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = gauge };
            gauge.FieldsList.Add(count);
            gauge.BaseAbstractTypes.Add(Contract);
            gauge.MethodsList.Add(new Method("Bump", task, [], modifiers)
            {
                DeclaringType = gauge,
                Body = HandBuiltModel.Block(Return(writes ? Store(count, HandBuiltModel.Literal(Model.Int32, 310L)) : Ref(count))),
            });
            Type.ConstraintsList.Add(new TypeConstraint(Contract));
        }

        public LifetimeFragments Model { get; } = new();

        public AbstractType Contract { get; }

        public Method Slot { get; }

        public TypeParameter Type { get; } = new("T", 0, new Scope(null), null);

        public ClassType Caller { get; } = HandBuiltModel.Class("Caller");

        public string Name => AsyncSlotReceiver.Name(Slot);

        public InvocationExpression Bump(Expression receiver)
        {
            return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Bump", task), [], task, Slot, []);
        }

        public string Emit(Block body, List<Parameter> parameters, bool isStatic = true)
        {
            var caller = new Method("Later", Model.Void, parameters, new MemberModifiers { IsStatic = isStatic }) { DeclaringType = Caller, Body = body };
            Caller.MethodsList.Add(caller);
            var unit = new CompilationUnit { SourcePath = "gauge.mist" };
            unit.Types.AddRange([Contract, gauge, Caller]);
            Model.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
            var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
            using var promotion = AsyncPromotion.Enter(Model.Model.Model);
            using var signatures = AsyncReceiverSignatures.Enter(Model.Model.Model);
            using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

            AsyncSlotReceiver.EmitContract(Slot, Contract, writer, diagnostics);
            AsyncSlotReceiver.EmitAnswers(gauge, writer, diagnostics, ref anyEmitted);
            BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);

            Assert.Empty(diagnostics.ToImmutableArray());
            return writer.ToString();
        }
    }
}