using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// MIST0010 refuses a direct constant pattern on a union, once per offending pattern. The two sites
/// place it differently: an <c>is</c> test reports at the whole expression, a switch arm at its own
/// pattern, so every scrutinee, expression and pattern here sits at a distinct offset.
/// </summary>
[Trait("Tier", "1")]
public sealed class UnsupportedUnionPatternRefusalTests
{
    private readonly HandBuiltModel built = new();
    private readonly UnionType union;

    public UnsupportedUnionPatternRefusalTests()
    {
        union = new UnionType([built.Type("Int32"), built.Type("String"), built.Type("Boolean")]);
    }

    [Fact]
    public void AnIsConstantTest_IsRefusedOnceAtTheIsExpression()
    {
        var tested = new IsPatternExpression(HandBuiltModel.Node(40, "narrow.mist"),
            Reference("x"), Constant(), built.Type("Boolean"));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(tested, writer, diagnostics);

        AssertRefusedOnceAt(diagnostics, "narrow.mist", 40);
        Assert.DoesNotContain("OrNull", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AnIsTypeTest_NarrowsThroughTheConstituentAccessorUnrefused()
    {
        var tested = new IsPatternExpression(HandBuiltModel.Node(40, "narrow.mist"),
            Reference("x"), TypeTest("Int32", "n"), built.Type("Boolean"));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitExpression(tested, writer, diagnostics);

        Assert.Equal("x.AsInt32OrNull is int n", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ASwitchConstantArm_IsRefusedOnceAtItsPattern()
    {
        var arm = new SwitchArm(HandBuiltModel.Node(60, "arm.mist"), Constant(), null, Number(1));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitArmHead(arm, union, union, writer, diagnostics);

        AssertRefusedOnceAt(diagnostics, "pattern.mist", 70);
        Assert.DoesNotContain("OrNull", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ASwitchArmTypeTest_BecomesAPropertyPatternOnTheConstituentAccessorUnrefused()
    {
        var arm = new SwitchArm(HandBuiltModel.Node(60, "arm.mist"), TypeTest("Int32", "n"), null, Number(1));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitArmHead(arm, union, union, writer, diagnostics);

        Assert.Equal("{ AsInt32OrNull: int n }", writer.ToString());
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private ComparisonPattern Constant()
    {
        return new ComparisonPattern(HandBuiltModel.Node(70, "pattern.mist"), union, ComparisonKind.Equal, Number(3));
    }

    private TypeTestPattern TypeTest(string constituent, string? binding = null)
    {
        var type = built.Type(constituent);
        var bound = binding is null ? null : new LocalVariable(binding, type);
        return new TypeTestPattern(HandBuiltModel.Node(90, "operand.mist"), type, bound, constituent: type);
    }

    private LiteralExpression Number(int value)
    {
        return HandBuiltModel.Literal(built.Type("Int32"), value, offset: 95);
    }

    private LocalReferenceExpression Reference(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(20, "scrutinee.mist"), new LocalVariable(name, union));
    }

    private static void AssertRefusedOnceAt(DiagnosticBag diagnostics, string path, int offset)
    {
        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(("MIST0010", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal((path, offset), (at.Path, at.Offset));
        Assert.Equal("Int32 | String | Boolean", Assert.IsType<TypeValue>(Assert.Single(refusal.Arguments)).Spelling);
    }
}