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
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        AsyncSlotReceiver.EmitContract(slot, contract, writer, diagnostics);
        AsyncSlotReceiver.EmitAnswers(gauge, writer, diagnostics, ref anyEmitted);
        BodyEmitter.EmitMethodBody(caller, body, writer, diagnostics);

        var name = AsyncSlotReceiver.Name(slot);
        var emitted = writer.ToString();
        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains($"static virtual System.Threading.Tasks.Task<int> {name}<ǀReceiver>(System.Runtime.CompilerServices.StrongBox<ǀReceiver> ǀcell)", emitted);
        Assert.Contains("=> ǀcell.Value!.Bump();", emitted);
        Assert.Contains($"Probe.IBump.{name}<ǀReceiver>", emitted);
        Assert.Contains("=> Gauge.Bump((System.Runtime.CompilerServices.StrongBox<Gauge>)(object)ǀcell);", emitted);
        Assert.Contains(callerHasCell ? $"return T.{name}<T>(value);" : "return value.Bump();", emitted);
    }

    private static AbstractType Contract(MistAssemblyKind kind)
    {
        return new AbstractType("IBump", "Probe", new Scope(null), null, null) { Assembly = new MistAssembly("Probe", kind) };
    }
}