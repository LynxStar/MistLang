using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class OvertakenDefaultsTests
{
    private const string Through = "((Refusal.IG<int>)value).Pick()";
    private const string Kept = "((Refusal.IG<int>)value).Pick\u01c0Default()";

    private readonly QualifiedFixture shape = new(withDefault: true);
    private readonly ClassType derived;

    public OvertakenDefaultsTests()
    {
        derived = shape.Fragment.Class("D");
        derived.BaseType = shape.Concrete;
    }

    [Theory]
    [InlineData("Pick", Kept)]
    [InlineData("Other", Through)]
    public void ACallByNameOnTheBaseRunsItsDefaultWhereADerivingClassAnswersTheSlot(string answer, string expected)
    {
        _ = DeclarationFragments.Method(derived, answer, shape.Integer);

        using var overtaken = Enter();

        Assert.Equal(expected, Call(shape.Slot, shape.OfInt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheInterfaceKeepsTheDefaultsBodyOnlyWhereItIsOvertaken(bool answered)
    {
        _ = DeclarationFragments.Method(derived, answered ? "Pick" : "Other", shape.Integer);
        var writer = new CSharpWriter();

        using var overtaken = Enter();
        TypeEmitter.EmitInterfaceMethod(shape.Slot, writer, new DiagnosticBag());

        Assert.Equal(answered, writer.ToString().Contains("sealed T Pick\u01c0Default()", StringComparison.Ordinal));
    }

    [Fact]
    public void DefaultsOfTwoAbstractsUnderOneNameAreKeptToo()
    {
        var other = shape.Fragment.Abstract("IOther");
        var slot = QualifiedFixture.Default(other, "Pick", shape.Integer);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        shape.Concrete.BaseAbstractTypes.Add(other);
        _ = DeclarationFragments.Method(derived, "Pick", shape.Integer);

        using var overtaken = Enter();

        Assert.Equal(Kept, Call(shape.Slot, shape.OfInt));
        Assert.Equal("((IOther)value).Pick\u01c0Default()", Call(slot, other));
    }

    [Fact]
    public void AClosingTheBaseAnswersWithAMappedMemberKeepsItsCall()
    {
        var next = DeclarationFragments.Method(shape.Concrete, "Next", shape.Integer);
        var closed = new Method("Pick", shape.Integer, [], DeclarationFragments.Public) { DeclaringType = shape.Contract };
        shape.Concrete.ConformancesList.Add(new ConformanceDeclaration(shape.Concrete, shape.OfInt, "Fixture",
            [new MethodMapping(next, closed, shape.OfInt)], [], HandBuiltModel.Node(70)));
        _ = DeclarationFragments.Method(derived, "Pick", shape.Integer);

        using var overtaken = Enter();

        Assert.Null(OvertakenDefaults.Name(shape.Concrete, shape.Slot, shape.OfInt));
        Assert.NotNull(OvertakenDefaults.Name(shape.Concrete, shape.Slot, shape.OfText));
    }

    [Fact]
    public void ABareUseInAnAccessorNamesTheKeptDefaultThroughItsClosing()
    {
        _ = DeclarationFragments.Method(derived, "Pick", shape.Integer);
        var reference = new MethodReferenceExpression(HandBuiltModel.Node(), shape.Slot) { DefaultClosing = shape.OfInt };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, shape.Slot, new FunctionType([], shape.Integer)) { DefaultClosing = shape.OfInt };

        using var overtaken = Enter();
        using var accessor = BodyEmitter.EnterAccessorBody(shape.Concrete, shape.Concrete);

        Assert.Equal("((Refusal.IG<int>)this).Pick\u01c0Default", BodyEmitter.Render(reference, new DiagnosticBag()));
        Assert.Equal("((Refusal.IG<int>)this).Pick\u01c0Default", BodyEmitter.Render(group, new DiagnosticBag()));
    }

    private IDisposable Enter()
    {
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange(shape.Fragment.Types.OfType<DeclaredType>());
        shape.Fragment.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        return OvertakenDefaults.Enter(shape.Fragment.Built.Model);
    }

    private string Call(Method slot, IMistType closing)
    {
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", shape.Concrete));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, shape.Integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), access, [], shape.Integer, slot, []) { DefaultClosing = closing };

        return BodyEmitter.Render(call, new DiagnosticBag());
    }
}