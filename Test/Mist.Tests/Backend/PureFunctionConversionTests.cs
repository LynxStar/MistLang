// Tier 2 (Functional): Requirement 16 -- a lambda converts to a pure function type only when it keeps
// Requirements 6 and 7 judged where it converts, a captured variable is readable only when nothing can
// assign it after the capture, a method group only when its method is pure, and a pure function value is
// callable from a pure scope where a plain one is not. The purity rule judges each hand-built body.

using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PureFunctionConversionTests
{
    private readonly PuritySpecFragments fixture = new();

    private const string Writes = "MIST0137";
    private const string ReadsMutable = "MIST0138";
    private const string CallsImpure = "MIST0139";
    private const string FunctionRequired = "MIST0142";

    [Fact]
    public void LambdaAddingOneToItsParameter()
    {
        Assert.Empty(fixture.ConvertingALambda(n => fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, fixture.Number(1))));
    }

    [Fact]
    public void LambdaReadingAReadonlyStatic()
    {
        Assert.Empty(fixture.ConvertingALambda(n => fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, PuritySpecFragments.StaticRead(fixture.Limit))));
    }

    [Fact]
    public void PureLambdaAddingOneToItsParameter()
    {
        Assert.Empty(fixture.ConvertingALambda(n => fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, fixture.Number(1)), declared: true));
    }

    [Fact]
    public void LambdaWritingAnArrayItAllocated()
    {
        Assert.Empty(fixture.ConvertingABlockLambda(fixture.FillingAnArrayWith));
    }

    [Fact]
    public void LambdaPassedToAPureFunctionParameter()
    {
        Assert.Empty(fixture.PassingALambda(n => PuritySpecFragments.Returning(fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, fixture.Number(1)))));
    }

    [Fact]
    public void LambdaWritingAStatic()
    {
        var finding = Assert.Single(fixture.ConvertingABlockLambda(fixture.WritingAStaticWith));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void PureLambdaWritingAStatic()
    {
        var finding = Assert.Single(fixture.ConvertingABlockLambda(fixture.WritingAStaticWith, declared: true));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void LambdaPassedToAPureFunctionParameterWritingAStatic()
    {
        var finding = Assert.Single(fixture.PassingALambda(fixture.WritingAStaticWith));

        Assert.Equal(Writes, finding.Number.Value);
        Assert.Contains("lambda", finding.Message, StringComparison.Ordinal);
        Assert.Equal(38, finding.Position().Start.Column);
    }

    [Fact]
    public void LambdaReadingAMutableStatic()
    {
        Assert.Equal(ReadsMutable, Assert.Single(fixture.ConvertingALambda(n => fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, PuritySpecFragments.StaticRead(fixture.Counter, 37)))).Number.Value);
    }

    [Fact]
    public void PureLambdaReadingAMutableStatic()
    {
        Assert.Equal(ReadsMutable, Assert.Single(fixture.ConvertingALambda(n => fixture.Arithmetic(PuritySpecFragments.Ref(n), BinaryOperatorKind.Add, PuritySpecFragments.StaticRead(fixture.Counter, 37)), declared: true)).Number.Value);
    }

    [Fact]
    public void LambdaCapturingAReadonlyLocal()
    {
        Assert.Empty(fixture.CapturingALocal(isReadonly: true));
    }

    [Fact]
    public void LambdaCapturingALocalNothingReassigns()
    {
        Assert.Empty(fixture.CapturingALocal());
    }

    [Fact]
    public void PureLambdaCapturingAReadonlyLocal()
    {
        Assert.Empty(fixture.CapturingALocal(isReadonly: true, declared: true));
    }

    [Fact]
    public void LambdaCapturingALocalReassignedBeforeTheCapture()
    {
        var finding = Assert.Single(fixture.CapturingALocal(reassignedBefore: true));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains("'k'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LambdaCapturingALocalReassignedAfterTheCapture()
    {
        var finding = Assert.Single(fixture.CapturingALocal(reassignedAfter: true));

        Assert.Equal(ReadsMutable, finding.Number.Value);
        Assert.Contains("'k'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MethodGroupOfADeclaredPureMethod()
    {
        Assert.Empty(fixture.ConvertingAMethodGroup(ops => ops.Inc));
    }

    [Fact]
    public void MethodGroupOfAnInferredPureMethod()
    {
        Assert.Empty(fixture.ConvertingAMethodGroup(ops => ops.Plain));
    }

    [Fact]
    public void MethodGroupPassedToAPureFunctionParameter()
    {
        Assert.Empty(fixture.PassingAMethodGroup(ops => ops.Inc));
    }

    [Fact]
    public void MethodGroupOfAnImpureMethod()
    {
        var finding = Assert.Single(fixture.ConvertingAMethodGroup(ops => ops.Bump));

        Assert.Equal(FunctionRequired, finding.Number.Value);
        Assert.Contains("Bump", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void MethodGroupOfAnImpureMethodPassedToAPureFunctionParameter()
    {
        var finding = Assert.Single(fixture.PassingAMethodGroup(ops => ops.Bump));

        Assert.Equal(FunctionRequired, finding.Number.Value);
        Assert.Contains("Bump", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APureScopeMayInvokeAPureFunctionValueItWasGiven()
    {
        Assert.Empty(fixture.Judge(new PurityAnalyzer(), fixture.Ops().Twice));
    }

    [Fact]
    public void APureScopeMayNotInvokeAPlainFunctionValue()
    {
        var finding = Assert.Single(fixture.InvokingAPlainFunctionValue());

        Assert.Equal(CallsImpure, finding.Number.Value);
        Assert.Contains("'Apply'", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APureFunctionValueIsCallableFromALocalReadonlyScopeToo()
    {
        Assert.Empty(fixture.InvokingAPureFunctionValueFromALocalReadonlyMethod());
    }
}