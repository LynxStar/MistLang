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

public sealed class AsyncStructReceiverTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void TheCalledMembersWriteDeterminesWhetherThisNeedsStorage(bool writes)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.None);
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

        Assert.Equal(writes, AsyncStructReceiver.NeedsCell(method));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true)]
    [InlineData(false)]
    public void ADefaultUsesTheStructsImplementationToDecideWhetherItWrites(bool writes)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.None);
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
        var method = new Method("Later", f.Int32, [], new MemberModifiers { IsAsync = true })
        {
            DeclaringType = contract,
            Body = HandBuiltModel.Block(Return(new InvocationExpression(HandBuiltModel.Node(), target, [], f.Int32, slot, []))),
        };

        Assert.Equal(writes, AsyncStructReceiver.WritesReceiver(method, type));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(SubstructuralDiscipline.None, true)]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    public void TheAsyncBodyOperatesOnTheCallersStruct(SubstructuralDiscipline discipline, bool promoted)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", discipline);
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
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("StrongBox<Value> @this)", emitted, StringComparison.Ordinal);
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
    [InlineData("element", "this expression does not name a location carried in a storage cell")]
    [InlineData("alias", "the local is a lease or ref alias, not its own storage")]
    public void AReceiverWithoutItsOwnCellIsRefusedAtTheCall(string form, string reason)
    {
        var f = new LifetimeFragments();
        var type = (StructType)f.DisciplinedValue("struct", SubstructuralDiscipline.None);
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
            "field" => new MemberAccessExpression(node, Ref(f.Local("h", f.Box)), "Meter", type),
            "element" => new IndexExpression(node, Ref(f.Local("a")), HandBuiltModel.Literal(f.Int32, 0L), type),
            _ => Ref(new LocalVariable("alias", type) { IsRef = true }),
        };
        var call = new InvocationExpression(node, new MemberAccessExpression(node, target, method.Name, f.Int32, isConditional: form == "conditional"), [], f.Int32, method, []);
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitBlock(HandBuiltModel.Block(Run(call)), new CSharpWriter(), diagnostics);

        var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
        Assert.Equal(new EnumValue(reason), diagnostic.Arguments[1]);
    }
}