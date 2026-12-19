using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedBorrowedOptionalMethod_UsesTheClosedTypeAndOmitsItsConstraint(bool isStruct)
    {
        var use = Borrower("Use", HandBuiltModel.Block(), out var item);
        use.ParametersList.Add(Borrowed("value", new UnionType([item, f.Void])));
        var closing = OwnedClosing(isStruct);

        var emitted = EmitClosed(use, closing);

        var parameterType = isStruct ? $"MistOptionalLoan<{closing.Name}>" : $"ref {closing.Name}?";
        Assert.Contains($"void Use__Probe_{closing.Name}(scoped {parameterType} value)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("where ", emitted, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ALocalBorrowedOptionalFunction_UsesTheEnclosingMethodsClosing(bool isStruct)
    {
        var body = HandBuiltModel.Block();
        var forward = Borrower("Forward", body, out var item);
        forward.ParametersList.Add(Borrowed("source", item));
        var parameter = Borrowed("value", new UnionType([item, f.Void]));
        var local = new Method("Use", f.Void, [parameter], default) { Body = HandBuiltModel.Block() };
        var binding = new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter };
        body.Statements = [new LocalFunctionStatement(local, [binding])];
        var closing = OwnedClosing(isStruct);

        var emitted = EmitClosed(forward, closing);

        Assert.Contains($"void Forward__Probe_{closing.Name}(", emitted, StringComparison.Ordinal);
        var parameterType = isStruct ? $"MistOptionalLoan<{closing.Name}>" : $"ref {closing.Name}?";
        Assert.Contains($"void Use(scoped {parameterType} value)", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("where ", emitted, StringComparison.Ordinal);
    }

    private Method Borrower(string name, Block body, out TypeParameter item)
    {
        var owner = f.Source("Holder", null);
        var method = new Method(name, f.Void, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new Scope(owner.Scope),
            Body = body,
        };
        item = new TypeParameter("T", 0, method.Scope!, null) { DeclaringMethod = method };
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        item.ConstraintsList.Add(new TypeConstraint(new AbstractType("IBump", "Probe", new Scope(null), null, null)));
        method.TypeParametersList.Add(item);
        return method;
    }

    private static ConcreteType OwnedClosing(bool isStruct)
    {
        return isStruct ? HandBuiltModel.OwnedStruct("Plain") : HandBuiltModel.OwnedClass("Box");
    }

    private static Parameter Borrowed(string name, IMistType type)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, OwnershipKind.Borrowed));
    }

    private static string EmitClosed(Method method, IMistType closing)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var specialization = TypeEmitter.Specializing(method, [closing]);

        MethodEmitter.Emit(method, emitReadonly: false, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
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