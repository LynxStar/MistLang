using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class SpecializedMethodConstraintTests
{
    private readonly NativeSlotFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void ACopyClosedOverADependentParameter_StatesNoConstraintForIt()
    {
        var run = Generic(out var arguments);

        Assert.Equal(["where K : class", "where TM : IConstIntegral"], MethodEmitter.ConstraintLines(run));

        using(UnionSpecialization.For(run, arguments))
        {
            Assert.Empty(MethodEmitter.ConstraintLines(run));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ACopyClosedOverADependentParameter_DeclaresNoTypeParameter()
    {
        var run = Generic(out var arguments);

        Assert.Equal("void Run<K, TM>()", MethodEmitter.EmitSignature(run, new DiagnosticBag()));

        using(UnionSpecialization.For(run, arguments))
        {
            Assert.Equal($"void {UnionSpecialization.Name(run, arguments)}()", MethodEmitter.EmitSignature(run, new DiagnosticBag()));
        }
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnotherMethodEmittedInsideACopy_KeepsItsOwnConstraints()
    {
        var run = Generic(out var arguments);
        var other = Generic(out _);

        using(UnionSpecialization.For(run, arguments))
        {
            Assert.Equal(["where K : class", "where TM : IConstIntegral"], MethodEmitter.ConstraintLines(other));
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACopysDeclaration_IsItsSignatureAndItsBodyAlone()
    {
        var run = Generic(out var arguments);
        var writer = new CSharpWriter();

        using(UnionSpecialization.For(run, arguments))
        {
            MethodEmitter.Emit(run, emitReadonly: false, writer, new DiagnosticBag());
        }

        Assert.DoesNotContain("where", writer.ToString(), StringComparison.Ordinal);
    }

    private Method Generic(out IReadOnlyList<IMistType> arguments)
    {
        var run = f.Member(f.Source("Holder", null), "Run", f.Void, isStatic: true);
        var kind = new TypeParameter("K", 0, run.Scope!, null) { DeclaringMethod = run };
        kind.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Class));
        run.TypeParametersList.Add(kind);
        run.TypeParametersList.Add(new TypeParameter("M", 1, run.Scope!, null) { DeclaringMethod = run, IsDependent = true, Domain = f.Int });

        arguments = [f.Text, new LiftedType(f.Int, 5L)];
        return run;
    }
}