using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnsupportedStatementEmissionTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AnUnsupportedStatementIsRefusedAtItsOwnNodeWhileTheRestOfTheBlockIsEmitted()
    {
        // Hand-built because every grammar input that binds to UnsupportedStatement has already
        // reported an error, and the pipeline stops before emission on one.
        var node = new VarTupleDeconstructionVariableDeclarationStatementNode
        {
            Span = new Storm.Runtime.SourceSpan(12, 9),
            Origin = new ParsedOrigin(new SourceText("deconstruct.mist", new string(' ', 40))),
        };
        var int32 = built.Type("Int32");
        var block = HandBuiltModel.Block(
            new LocalDeclarationStatement(new LocalVariable("before", int32), HandBuiltModel.Literal(int32, 1L, offset: 2)),
            new UnsupportedStatement(node),
            new LocalDeclarationStatement(new LocalVariable("after", int32), HandBuiltModel.Literal(int32, 2L, offset: 30)));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var writer = new CSharpWriter();

        BodyEmitter.EmitBlock(block, writer, diagnostics);

        var refusal = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal(("MIST0007", DiagnosticSeverity.Error), (refusal.Number.Value, refusal.Severity));
        var at = Assert.IsType<SourceRange>(refusal.Location);
        Assert.Equal(("deconstruct.mist", 12, 9), (at.Path, at.Offset, at.Length));

        const string expected = """
            int before = 1;
            /* unsupported statement: VarTupleDeconstructionVariableDeclarationStatementNode */
            int after = 2;
            """;
        Assert.Equal(expected.ReplaceLineEndings(" "), writer.ToString().TrimEnd().ReplaceLineEndings(" "), ignoreAllWhiteSpace: true);
    }
}