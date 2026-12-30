using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LoopExitAnalyzerTests
{
    private readonly HandBuiltModel input = new();

    private IMistType Int => input.Type("Int32");

    [Theory]
    [InlineData("body")]
    [InlineData("branch")]
    [InlineData("lambda in a loop")]
    [InlineData("local function in a loop")]
    [InlineData("async block in a loop")]
    [InlineData("after a loop")]
    public void ABreakWithNoLoopInItsOwnBodyIsRefusedAtTheBreak(string place)
    {
        var stray = Break(37);
        Statement body = place switch
        {
            "body" => stray,
            "branch" => new IfStatement(True(), HandBuiltModel.Block(stray), null),
            "lambda in a loop" => While(Run(Lambda(stray))),
            "local function in a loop" => While(Function(stray)),
            "async block in a loop" => While(Run(Async(stray))),
            _ => HandBuiltModel.Block(While(Break(5)), stray),
        };

        var finding = Assert.Single(input.Analyze(new LoopExitAnalyzer(), HandBuiltModel.Block(body)));

        Assert.Equal(("MIST0694", 38), (finding.Number.Value, finding.Position().Start.Column));
    }

    [Fact]
    public void OnlyBreaksOutsideTheirOwnLoopsReachTheDiagnosticAtTheirWrittenSites()
    {
        var bare = new BreakStatement { Node = ParsedSyntax.Statement("\n\n" + new string(' ', 32) + "break;") };
        var lambda = new BreakStatement { Node = ParsedSyntax.Statement("\n\n\n" + new string(' ', 75) + "break;") };
        var local = new BreakStatement { Node = ParsedSyntax.Statement("\n\n\n\n" + new string(' ', 62) + "break;") };
        var legal = new BreakStatement { Node = ParsedSyntax.Statement("break;") };
        var body = HandBuiltModel.Block(bare, While(Run(Lambda(lambda))), While(Function(local)),
            new ForStatement(null, null, null, HandBuiltModel.Block(new IfStatement(True(), HandBuiltModel.Block(legal), null))));

        Assert.Equal([bare, lambda, local], LoopExitAnalyzer.OutsideLoops(body));
        var findings = input.Analyze(new LoopExitAnalyzer(), body);
        Assert.Equal(
            [("MIST0694", 3, 33), ("MIST0694", 4, 76), ("MIST0694", 5, 63)],
            findings.Select(finding => (finding.Number.Value, finding.Position().Start.Line, finding.Position().Start.Column)).Order());
    }

    [Theory]
    [InlineData("while")]
    [InlineData("for")]
    [InlineData("foreach")]
    [InlineData("branch in a loop")]
    [InlineData("loop in a lambda")]
    public void ABreakInsideALoopOfItsOwnBodyIsAdmitted(string place)
    {
        var exit = Break(37);
        Statement body = place switch
        {
            "while" => While(exit),
            "for" => new ForStatement(null, null, null, HandBuiltModel.Block(exit)),
            "foreach" => new ForEachStatement(new LocalVariable("item", Int), HandBuiltModel.Literal(Int, 0), HandBuiltModel.Block(exit)),
            "branch in a loop" => While(new IfStatement(True(), HandBuiltModel.Block(exit), null)),
            _ => Run(Lambda(While(exit))),
        };

        Assert.Empty(input.Analyze(new LoopExitAnalyzer(), HandBuiltModel.Block(body)));
    }

    private static BreakStatement Break(int column)
    {
        return new BreakStatement { Node = HandBuiltModel.Node(column) };
    }

    private WhileStatement While(Statement inside)
    {
        return new WhileStatement(True(), HandBuiltModel.Block(inside));
    }

    private LiteralExpression True()
    {
        return HandBuiltModel.Literal(input.Type("Boolean"), true);
    }

    private LambdaExpression Lambda(Statement inside)
    {
        return new LambdaExpression(HandBuiltModel.Node(3), [], null, HandBuiltModel.Block(inside), false, new FunctionType([], input.Type("Void")));
    }

    private AsyncBlockExpression Async(Statement inside)
    {
        return new AsyncBlockExpression(HandBuiltModel.Node(3), HandBuiltModel.Block(inside), input.Type("Void"), isValueTask: false);
    }

    private LocalFunctionStatement Function(Statement inside)
    {
        return new LocalFunctionStatement(
            new Method("Leave", input.Type("Void"), [], new MemberModifiers()) { Body = HandBuiltModel.Block(inside) }, []);
    }

    private static ExpressionStatement Run(Expression expression)
    {
        return new ExpressionStatement(expression);
    }
}