using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class NestedStatementTests
{
    [Fact]
    public void AnIfYieldsItsImmediateBranchesInOrder()
    {
        var condition = new UnresolvedExpression(HandBuiltModel.Node(1));
        var then = HandBuiltModel.Block();
        var alternative = HandBuiltModel.Block();
        var elseIf = new IfStatement(condition, HandBuiltModel.Block(), alternative);

        Assert.Equal([then], BodyWalker.NestedStatements(new IfStatement(condition, then, null)));
        Assert.Equal([then, alternative], BodyWalker.NestedStatements(new IfStatement(condition, then, alternative)));
        Assert.Equal([then, elseIf], BodyWalker.NestedStatements(new IfStatement(condition, then, elseIf)));
    }

    [Fact]
    public void ACountedLoopYieldsItsInitializerThenItsBody()
    {
        var expression = new UnresolvedExpression(HandBuiltModel.Node(1));
        var initializer = new ExpressionStatement(expression);
        var body = HandBuiltModel.Block();

        Assert.Equal([initializer, body], BodyWalker.NestedStatements(new ForStatement(initializer, expression, expression, body)));
        Assert.Equal([body], BodyWalker.NestedStatements(new ForStatement(null, null, null, body)));
    }

    [Fact]
    public void ABlockYieldsItsStatementsWithoutFlatteningNestedBodies()
    {
        var expression = new UnresolvedExpression(HandBuiltModel.Node(1));
        var body = HandBuiltModel.Block(new BreakStatement());
        var loop = new WhileStatement(expression, body);
        var each = new ForEachStatement(new LocalVariable("item", UnknownType.Instance), expression, body);
        var scope = new WithBlockStatement(expression, body);
        var function = new LocalFunctionStatement(new Method("Nested", UnknownType.Instance, [], default) { Body = body }, []);
        var block = HandBuiltModel.Block(loop, each, scope, function);

        Assert.Equal([loop, each, scope, function], BodyWalker.NestedStatements(block));
        Assert.Equal([body], BodyWalker.NestedStatements(loop));
        Assert.Equal([body], BodyWalker.NestedStatements(each));
        Assert.Equal([body], BodyWalker.NestedStatements(scope));
        Assert.Equal([body], BodyWalker.NestedStatements(function));
    }
}