using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AsyncLentParameterEmissionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOwnedGenericAsyncBorrowSharesTheCellForItsClosing(bool valueType)
    {
        var f = new LifetimeFragments();
        var owner = HandBuiltModel.Class("Host");
        var open = (TypeParameter)ProgramAnalysis.LendingConventionTests.Type("owned type parameter");
        owner.TypeParametersList.Add(open);
        var type = valueType ? (IMistType)HandBuiltModel.OwnedStruct("Gauge") : HandBuiltModel.Class("Box");
        var parameter = Owned("p", open, OwnershipKind.Borrowed);
        var incoming = Ref(parameter);
        var method = new Method("Later", open, [parameter], new MemberModifiers { IsStatic = true, IsAsync = true })
        {
            Body = HandBuiltModel.Block(new ReturnStatement(incoming, open)),
            DeclaringType = owner,
        };
        var lender = f.Local("lender", type, OwnershipKind.Owned);
        var callee = new MethodReferenceExpression(incoming.Node, method);
        var call = new InvocationExpression(incoming.Node, callee, [Ref(lender)], type, method, [type]);
        var body = HandBuiltModel.Block(Declare(lender, Fresh(type)), Run(call));
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        MethodEmitter.Emit(method, false, writer, diagnostics);
        BodyEmitter.EmitBlock(body, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Contains("MistAsyncLoan<T> p)", code);
        Assert.Contains("return p.Value;", code);
        Assert.Contains($"StrongBox<{type.Name}>();", code);
        Assert.Contains($"lender.Value = new {type.Name}();", code);
        var argument = valueType ? "new MistAsyncLoan<Gauge>((() => ref lender.Value))" : "MistAsyncLoan<Box>.Hold(lender.Value)";
        Assert.Contains($"Later({argument})", code);
    }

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
    public void AnAsyncBorrowForwardsItsLocationToAnotherAsyncBorrower()
    {
        var f = new LifetimeFragments();
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var parameter = Owned("p", plain, OwnershipKind.Borrowed);
        var other = Owned("q", plain, OwnershipKind.Borrowed);
        var modifiers = new MemberModifiers { IsStatic = true, IsAsync = true };
        var later = new Method("Later", f.Int32, [other], modifiers) { Body = HandBuiltModel.Block(), DeclaringType = f.Sink };
        var forward = new Method("Forward", f.Int32, [parameter], modifiers)
        {
            Body = HandBuiltModel.Block(Run(f.Call(later, Ref(parameter)))),
            DeclaringType = f.Sink,
        };
        var caller = new Method("Call", f.Int32, [], modifiers)
        {
            Body = HandBuiltModel.Block(Run(f.Call(forward, Fresh(plain)))),
            DeclaringType = f.Sink,
        };
        f.AddSourceTypes(f.Sink);
        f.Sink.MethodsList.AddRange([later, forward, caller]);

        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        var writer = new CSharpWriter();
        MethodEmitter.Emit(forward, false, writer, new DiagnosticBag());
        Assert.Contains("MistAsyncLoan<Plain> p)", writer.ToString());
        Assert.Contains("Later(p)", writer.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnAsyncSlotAndItsAnswerAgreeOnAvailableStorage(bool alsoLocal, bool mapped)
    {
        var f = new LifetimeFragments();
        var plain = HandBuiltModel.OwnedStruct("Plain");
        var field = OwnedSlotFragments.Hold(f.Box, "Field", plain);
        var contract = new AbstractType("IWorker", "Probe", f.Sink.Scope, null, null);
        var modifiers = new MemberModifiers { IsAsync = true, Accessibility = Accessibility.Public };
        var slot = new Method("Later", f.Int32, [Owned("p", plain, OwnershipKind.Borrowed)], modifiers) { DeclaringType = contract };
        var answer = new Method(mapped ? "Work" : "Later", f.Int32, [Owned("q", plain, OwnershipKind.Borrowed)], modifiers)
        {
            DeclaringType = f.Sink,
            Body = HandBuiltModel.Block(),
        };
        var owner = f.Local("owner", plain, OwnershipKind.Owned);
        var read = Run(f.Call(slot, OwnedSlotFragments.Access(Ref(f.Local("box", f.Box)), field)));
        var caller = new Method("Call", f.Int32, [], modifiers)
        {
            DeclaringType = f.Sink,
            Body = alsoLocal ? HandBuiltModel.Block(read, Declare(owner, Fresh(plain)), Run(f.Call(slot, Ref(owner)))) : HandBuiltModel.Block(read),
        };
        f.AddSourceTypes(contract, f.Sink);
        contract.MethodsList.Add(slot);
        if(mapped)
        {
            f.Sink.ConformancesList.Add(new ConformanceDeclaration(f.Sink, contract, "Probe",
                [new MethodMapping(answer, slot, contract)], [], HandBuiltModel.Node()));
        }
        else
        {
            f.Sink.BaseAbstractTypes.Add(contract);
        }

        f.Sink.MethodsList.AddRange([answer, caller]);
        using var promotion = AsyncPromotion.Enter(f.Model.Model);

        foreach(var method in new[] { slot, answer })
        {
            Assert.Contains("MistAsyncLoan<Plain>", ParameterEmitter.Emit(method.ParametersList, new DiagnosticBag(), method: method));
        }

        var calls = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitMethodBody(caller, caller.Body!, calls, diagnostics);
        _ = AssertReason(diagnostics.ToImmutableArray(),
            "a field cannot supply its storage cell. Move the field value into an owning local, lend that local, then put the value back");
        Assert.DoesNotContain("Hold(box.Field)", calls.ToString());
        Assert.Equal(alsoLocal, calls.ToString().Contains("Later(new MistAsyncLoan<Plain>((() => ref owner.Value)))", StringComparison.Ordinal));

        if(mapped)
        {
            var writer = new CSharpWriter();
            var emitted = false;
            ConformanceEmitter.Emit(f.Sink, writer, new DiagnosticBag(), ref emitted);
            Assert.Contains("MistAsyncLoan<Plain> p) => this.Work(p);", writer.ToString());
        }
    }

    [Fact]
    public void ABorrowOfATemporaryHoldsTheValueForTheAsyncCall()
    {
        var f = new LifetimeFragments();
        var type = HandBuiltModel.OwnedStruct("Plain");
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var method = new Method("Peek", f.Int32, [parameter], new MemberModifiers { IsAsync = true, IsStatic = true })
        {
            Body = HandBuiltModel.Block(),
            DeclaringType = f.Sink,
        };
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([Fresh(type)], [parameter], [type], writer, diagnostics, method);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal("MistAsyncLoan<Plain>.Hold(new Plain())", writer.ToString());
    }

    [Fact]
    public void ATemporaryCannotSupplyAnAsyncStorageCell()
    {
        var f = new LifetimeFragments();
        var parameter = Owned("g", f.DisciplinedValue("struct", SubstructuralDiscipline.Linear), OwnershipKind.Borrowed);
        var method = new Method("Peek", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var diagnostics = new DiagnosticBag();

        BodyEmitter.EmitArguments([Fresh(parameter.Type)], [parameter], [parameter.Type], new CSharpWriter(), diagnostics, method);

        _ = AssertReason(diagnostics.ToImmutableArray(), "this expression does not name a location carried in a storage cell");
    }

    [Fact]
    public void AResumedLeaseUsesTheOriginalOwnersCellField()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Affine);
        var owner = f.Local("owner", type, OwnershipKind.Owned);
        var lease = f.Local("lease", type, OwnershipKind.Borrowed);
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var later = new Method("Later", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var pending = new LocalVariable("pending", f.Task);
        var body = HandBuiltModel.Block(Declare(owner, Fresh(type)), Run(f.Call(later, Ref(owner))),
            HandBuiltModel.Block(Declare(lease, Ref(owner)), Run(Drop(pending)), new ReturnStatement(f.Count(lease), f.Int32)));
        var (code, diagnostics) = Emit(body);

        Assert.Empty(diagnostics);
        Assert.Contains("StrongBox<Value>", code, StringComparison.Ordinal);
        Assert.Contains("Later(owner)", code, StringComparison.Ordinal);
        Assert.Contains("await pending;", code, StringComparison.Ordinal);
        Assert.Contains("return owner.Value.Count;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Value lease", code, StringComparison.Ordinal);
        Assert.DoesNotContain(".Value.Value", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwningLocalLendsItsCellToAsyncAndItsFieldToSync()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var owner = f.Local("owner", type, OwnershipKind.Owned);
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var later = new Method("Later", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var now = new Method("Now", f.Int32, [parameter], default);
        var body = HandBuiltModel.Block(Declare(owner, Fresh(type)), Run(f.Call(later, Ref(owner))), Run(f.Call(now, Ref(owner))));
        var (code, diagnostics) = Emit(body);

        Assert.Empty(diagnostics);
        Assert.Contains("Later(owner)", code, StringComparison.Ordinal);
        Assert.Contains("Now(ref owner.Value)", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALeaseOrRefAliasCannotAcquireACell(bool alias)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Affine);
        var lender = f.Local("lender", type, OwnershipKind.Owned);
        var local = new LocalVariable("local", type) { IsRef = alias, Ownership = alias ? OwnershipKind.Unrestricted : OwnershipKind.Borrowed };
        var later = new Method("Later", f.Int32, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var body = HandBuiltModel.Block(Declare(lender, Fresh(type)), Declare(local, Ref(lender)), Run(f.Call(later, Ref(local))));
        var (code, diagnostics) = Emit(body);

        _ = AssertReason(diagnostics, "the local is a lease or ref alias, not its own storage");
        Assert.DoesNotContain("StrongBox<", code, StringComparison.Ordinal);
    }

    [Fact]
    public void CellsOfDifferentStorageTypesCannotBePassed()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var owner = f.Local("owner", type, OwnershipKind.Owned);
        var other = HandBuiltModel.OwnedStruct("Other");
        var later = new Method("Later", f.Int32, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var argument = Ref(owner);
        var call = f.Call(later, argument);
        var body = HandBuiltModel.Block(Declare(owner, Fresh(type)), Run(new InvocationExpression(call.Node, call.Receiver, [argument], call.Type, later, [other])));
        var (_, diagnostics) = Emit(body);

        _ = AssertReason(diagnostics, "the lender and parameter require different storage types");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeconstructionOrPatternBindingHasNoCell(bool pattern)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Affine);
        var local = f.Local("local", type, OwnershipKind.Owned);
        var later = new Method("Later", f.Int32, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var call = Run(f.Call(later, Ref(local)));
        var tuple = f.Tuple(Fresh(type), HandBuiltModel.Literal(f.Int32, 0L));
        var body = pattern
            ? HandBuiltModel.Block(new IfStatement(new IsPatternExpression(HandBuiltModel.Node(), Fresh(type),
                new CatchAllPattern(HandBuiltModel.Node(), type, local), f.Boolean), HandBuiltModel.Block(call), null, conditionBinds: true))
            : HandBuiltModel.Block(new TupleDeconstructionStatement([local, f.Local("n", f.Int32)], tuple), call);
        var (code, diagnostics) = Emit(body);

        _ = AssertReason(diagnostics, "the local is introduced outside a standalone local declaration, for example by deconstruction or a pattern");
        Assert.DoesNotContain("StrongBox<", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned)]
    [InlineData(OwnershipKind.Unrestricted)]
    public void AnAsyncParameterNotBorrowedByLocationHasNoCell(OwnershipKind ownership)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var parameter = Owned("g", type, ownership);
        var local = new LocalVariable("g", type) { Parameter = parameter };
        var later = new Method("Later", f.Int32, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var body = HandBuiltModel.Block(Run(f.Call(later, Ref(local))));
        var caller = new Method("Caller", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = body };
        var (_, diagnostics) = Emit(body, caller);

        _ = AssertReason(diagnostics, "the parameter has no storage cell");
    }

    [Theory]
    [InlineData(false, "the local's type is restricted to the stack")]
    [InlineData(true, "the local reference is narrowed and cannot supply its original storage")]
    public void ACellRequiresAReusableLocal(bool narrowed, string reason)
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var local = f.Local("local", narrowed ? type : f.Lease, OwnershipKind.Owned);
        var later = new Method("Later", f.Int32, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var argument = narrowed ? new LocalReferenceExpression(HandBuiltModel.Node(), local, HandBuiltModel.Refined(type)) : Ref(local);
        var body = HandBuiltModel.Block(Declare(local, Fresh(local.Type)), Run(f.Call(later, argument)));
        var (code, diagnostics) = Emit(body);

        _ = AssertReason(diagnostics, reason);
        Assert.DoesNotContain("StrongBox<", code, StringComparison.Ordinal);
    }

    [Fact]
    public void AnAsyncConstructorBorrowsTheOwningLocalInItsCell()
    {
        var f = new LifetimeFragments();
        var type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var constructor = new Constructor("Reader", f.Box, [parameter], default)
        {
            DeclaringType = f.Box,
            Body = HandBuiltModel.Block(Run(Drop(new LocalVariable("pending", f.Task)))),
        };
        f.Box.ConstructorsList.Add(constructor);
        var unit = new CompilationUnit { SourcePath = "reader.mist" };
        unit.Types.Add(f.Box);
        f.Model.Model.AddSelfAssembly("probe").CompilationUnits.Add(unit);
        var owner = f.Local("owner", type, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(owner, Fresh(type)),
            Run(new NewExpression(HandBuiltModel.Node(), f.Box, [Ref(owner)], constructor, [], [type])));
        using var promotion = AsyncPromotion.Enter(f.Model.Model);
        var (code, diagnostics) = Emit(body);

        Assert.Empty(diagnostics);
        Assert.Contains("StrongBox<", code, StringComparison.Ordinal);
        Assert.Contains("(owner)", code, StringComparison.Ordinal);
    }

    [Fact]
    public void CallingARefusedStackOnlyParameterDoesNotReportItAgain()
    {
        var f = new LifetimeFragments();
        var parameter = Owned("g", f.Lease, OwnershipKind.Borrowed);
        var method = new Method("Later", f.Int32, [parameter], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var diagnostics = new DiagnosticBag();

        _ = ParameterEmitter.Emit(method.ParametersList, diagnostics, method: method);
        BodyEmitter.EmitArguments([Ref(f.Local("owner", f.Lease, OwnershipKind.Owned))], [parameter], [f.Lease], new CSharpWriter(), diagnostics, method);

        _ = AssertReason(diagnostics.ToImmutableArray(), "the struct is restricted to the stack");
    }

    private static (string Code, IReadOnlyList<Diagnostic> Diagnostics) Emit(Block body, Method? method = null)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var lifetimes = LifetimeLowering.Enter(LifetimePlan.Empty);
        if(method is null)
        {
            BodyEmitter.EmitBlock(body, writer, diagnostics);
        }
        else
        {
            BodyEmitter.EmitMethodBody(method, body, writer, diagnostics);
        }

        return (writer.ToString(), diagnostics.ToImmutableArray());
    }

    private static Diagnostic AssertReason(IReadOnlyList<Diagnostic> diagnostics, string reason)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
        Assert.Equal(new EnumValue(reason), diagnostic.Arguments[1]);
        return diagnostic;
    }
}