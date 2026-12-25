using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ExchangeFactTests
{
    private readonly HandBuiltRefinements h = new();
    private readonly LocalVariable a;
    private readonly LocalVariable b;

    public ExchangeFactTests()
    {
        a = new LocalVariable("a", h.Int);
        b = new LocalVariable("b", h.Int);
    }

    [Theory]
    [InlineData("taken-from")]
    [InlineData("replaced")]
    [InlineData("swapped")]
    [InlineData("swapped from the right")]
    public void AnExchangeForgetsWhatWasKnownOfTheLocationItWrites(string form)
    {
        Assert.Empty(Analyze(Guarded(Need())));
        Assert.Equal("MIST0272", Assert.Single(Analyze(Guarded(Write(form), Need()))).Number.Value);
    }

    [Fact]
    public void AnExchangeLaterInALoopBodyEndsWhatTheBodyNeededOnItsFirstPass()
    {
        Statement loop(bool written)
        {
            return new WhileStatement(HandBuiltRefinements.Local(h.Bool, "flag"), written ? HandBuiltModel.Block(Need(), Write("swapped")) : HandBuiltModel.Block(Need()));
        }

        Assert.Empty(Analyze(Guarded(loop(written: false))));
        Assert.Equal("MIST0272", Assert.Single(Analyze(Guarded(loop(written: true)))).Number.Value);
    }

    private Statement Write(string form)
    {
        Expression written = form switch
        {
            "taken-from" => HandBuiltRefinements.Assign(HandBuiltRefinements.Read(b), new ReplaceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), new DefaultExpression(HandBuiltModel.Node(), h.Int), h.Int, isTake: true)),
            "replaced" => new ReplaceExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(b), h.Int),
            "swapped from the right" => new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(b), HandBuiltRefinements.Read(a), h.Built.Type("Void")),
            _ => new SwapExpression(HandBuiltModel.Node(), HandBuiltRefinements.Read(a), HandBuiltRefinements.Read(b), h.Built.Type("Void")),
        };
        return HandBuiltRefinements.Evaluate(written);
    }

    private LocalDeclarationStatement Need()
    {
        return HandBuiltRefinements.Need(HandBuiltRefinements.Read(a), h.Refine(h.Int, ComparisonKind.GreaterThan, 0L));
    }

    private Block Guarded(params Statement[] statements)
    {
        return HandBuiltModel.Block(
            new LocalDeclarationStatement(a, h.Literal(5L)),
            new LocalDeclarationStatement(b, h.Literal(-1L)),
            HandBuiltRefinements.If(h.Binary(HandBuiltRefinements.Read(a), BinaryOperatorKind.GreaterThan, h.Literal(0L)), statements));
    }

    private IReadOnlyList<Mist.Common.Diagnostics.Diagnostic> Analyze(Block body)
    {
        return h.Built.Analyze(new RefinementAnalyzer(), body);
    }
}