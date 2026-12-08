using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncLentParameterEmissionTests
{
    [Theory]
    [InlineData(SubstructuralDiscipline.Linear, false)]
    [InlineData(SubstructuralDiscipline.Affine, true)]
    public void CallerAndBorrowerUseOneStorageCell(SubstructuralDiscipline discipline, bool promoted)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", discipline);
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var incoming = new LocalVariable("g", type) { Parameter = parameter };
        var method = new Method("Peek", f.Int32, [parameter], new MemberModifiers { IsStatic = true, IsAsync = !promoted })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(f.Count(incoming), f.Int32)),
        };
        if(promoted)
        {
            f.Model.Model.TaskDrops.RecordDrop(method);
        }

        var owner = f.Local("owner", type, OwnershipKind.Owned);
        var caller = HandBuiltModel.Block(Declare(owner, Fresh(type)), Run(f.Call(method, Ref(owner))),
            new ReturnStatement(f.Count(owner), f.Int32));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(caller, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        Assert.Contains("StrongBox<Value> g)", emitted, StringComparison.Ordinal);
        Assert.Contains("return g.Value.Count;", emitted, StringComparison.Ordinal);
        Assert.Contains("owner.Value = new Value();", emitted, StringComparison.Ordinal);
        Assert.Contains("Peek(owner)", emitted, StringComparison.Ordinal);
        Assert.Contains("return owner.Value.Count;", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void RelendingPassesTheCellToAnAsyncCallAndItsFieldToASyncCall()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var reference = Ref(new LocalVariable("g", type) { Parameter = parameter });
        var calleeParameter = Owned("other", type, OwnershipKind.Borrowed);
        var asynchronous = new Method("Later", f.Int32, [calleeParameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var synchronous = new Method("Now", f.Int32, [calleeParameter], default);
        var body = HandBuiltModel.Block(Run(f.Call(asynchronous, reference)), Run(f.Call(synchronous, reference)));
        var forward = new Method("Forward", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = body };
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);

        BodyEmitter.EmitMethodBody(forward, body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("Later(g)", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("Now(ref g.Value)", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AStackOnlyStructIsRefusedAtTheParameterEvenWithoutACaller()
    {
        var f = new LifetimeFragments();
        var parameter = Owned("g", f.Lease, OwnershipKind.Borrowed);
        var method = new Method("Peek", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var diagnostics = new DiagnosticBag();

        _ = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method);

        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }

    [Fact]
    public void ATemporaryCannotSupplyAnAsyncStorageCell()
    {
        var f = new LifetimeFragments();
        var parameter = Owned("g", f.DisciplinedValue("struct", SubstructuralDiscipline.Linear), OwnershipKind.Borrowed);
        var method = new Method("Peek", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitArguments([Fresh(parameter.Type)], [parameter], [parameter.Type], new CSharpWriter(), diagnostics, method);

        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, Assert.Single(diagnostics.ToImmutableArray()).Number);
    }
}