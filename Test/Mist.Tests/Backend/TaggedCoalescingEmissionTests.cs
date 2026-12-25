using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class TaggedCoalescingEmissionTests
{
    [Theory]
    [InlineData(false, @"\.WithoutVoid\(\)")]
    [InlineData(true, "")]
    public void ATaggedCoalesceTestsAbsenceAndEvaluatesOnlyTheSelectedBranch(bool fallbackCanBeVoid, string projection)
    {
        var text = BodyEmitter.Render(Choice(fallbackCanBeVoid), new DiagnosticBag());

        Assert.Matches($@"^\(maybe is \{{ IsVoid: false \}} (__e\d+) \? \1{projection} : fallback\)$", text);
    }

    [Fact]
    public void ASequencedTaggedCoalesceAssignsTheProjectedValueOrTheFallback()
    {
        var writer = new CSharpWriter();
        var result = ConditionalLowering.Emit(Choice(), true, writer, new DiagnosticBag(), location: false, readOnly: false, out _, out _);
        var text = writer.ToString().ReplaceLineEndings("\n");

        Assert.Matches($@"if \(maybe is \{{ IsVoid: false \}} (__e\d+)\)\n\{{\n    {result} = \1\.WithoutVoid\(\);\n\}}\nelse\n\{{\n    {result} = fallback;\n\}}", text);
    }

    [Fact]
    public void ADiscardedTaggedCoalesceRunsTheFallbackOnlyForTheVoidTag()
    {
        var writer = new CSharpWriter();
        var result = ConditionalLowering.Emit(Choice(), false, writer, new DiagnosticBag(), location: false, readOnly: false, out _, out _);

        Assert.Null(result);
        Assert.Equal("if (maybe is { IsVoid: true })\n{\n    _ = fallback;\n}\n", writer.ToString().ReplaceLineEndings("\n"));
    }

    private static CoalesceExpression Choice(bool fallbackCanBeVoid = false)
    {
        var gauge = HandBuiltModel.Struct("Gauge");
        var engine = HandBuiltModel.OwnedClass("Engine");
        var absent = new HandBuiltModel().Type("Void");
        var wide = new UnionType([engine, gauge, absent]);
        var result = fallbackCanBeVoid ? wide : new UnionType([engine, gauge]);
        var node = HandBuiltModel.Node();
        return new CoalesceExpression(node, new LocalReferenceExpression(node, new LocalVariable("maybe", wide)),
            new LocalReferenceExpression(node, new LocalVariable("fallback", result)), result);
    }
}