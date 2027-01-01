// Feature: structured-concurrency
// **Validates: Requirements 12.4, 12.5, 12.6**

using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public class AsyncParsingTests
{
    [Theory]
    [InlineData("class C { public async int Compute() { return 1; } }", "public async int Compute()")]
    [InlineData("class C { public static async int Compute() { return 1; } }", "public static async int Compute()")]
    [InlineData("class C { public void M() { var t = async foo(); } }", "async foo()")]
    [InlineData("class C { public void M() { var x = await task; } }", "await task")]
    [InlineData("class C { public void M() { var x = async foo() + 1; } }", "async foo() + 1")]
    [InlineData("class C { public void M() { var z = await x + y; } }", "await x + y")]
    public void AsyncAndAwaitSyntax_PrettyPrintsAsExpected(string source, string expected)
    {
        var printed = ParsedSyntax.PrintFile(source, "test.mist");

        Assert.Contains(expected, printed);
    }

    [Fact]
    public void AsyncModifier_ProducesAsyncModifierModifierNode()
    {
        const string source = "class C { public async int Compute() { return 1; } }";
        var cu = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
        var modifiers = methodMember.Method.Modifiers;

        Assert.Contains(modifiers, m => m is AsyncModifierModifierNode);
    }

    [Theory]
    [InlineData("class C { public async int Compute() { return 1; } }")]
    [InlineData("class C { public void M() { var t = async foo(); } }")]
    [InlineData("class C { public void M() { var x = await task; } }")]
    public void AsyncAndAwaitSyntax_RoundTripIsStable(string source)
    {
        var ast1 = ParsedSyntax.ParseFileOrFail(source, "test.mist");
        var printed1 = MistPrettyPrinter.Print(ast1, source);

        var ast2 = ParsedSyntax.ParseFileOrFail(printed1, "test.mist");
        var printed2 = MistPrettyPrinter.Print(ast2, printed1);

        Assert.Equal(printed1, printed2);
    }

    [Fact]
    public void AsyncExpression_ProducesAsyncExpressionUnaryNode()
    {
        const string source = "class C { public void M() { var t = async foo(); } }";
        var cu = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
        var block = methodMember.Method.Body.GetBlock();
        Assert.NotNull(block);

        var varDecl = block!.Statements[0] as VariableDeclarationStatementStatementNode;
        Assert.NotNull(varDecl);

        var inferred = varDecl!.VariableDeclaration as InferredVariableDeclarationVariableDeclarationStatementNode;
        Assert.NotNull(inferred);

        var assignment = inferred!.Initializer.AsAssignment();
        var unary = GetUnaryFromAssignment(assignment);
        _ = Assert.IsType<AsyncExpressionUnaryNode>(unary);
    }

    [Fact]
    public void AwaitExpression_ProducesAwaitExpressionUnaryNode()
    {
        const string source = "class C { public void M() { var x = await task; } }";
        var cu = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
        var block = methodMember.Method.Body.GetBlock();
        Assert.NotNull(block);

        var varDecl = block!.Statements[0] as VariableDeclarationStatementStatementNode;
        Assert.NotNull(varDecl);

        var inferred = varDecl!.VariableDeclaration as InferredVariableDeclarationVariableDeclarationStatementNode;
        Assert.NotNull(inferred);

        var assignment = inferred!.Initializer.AsAssignment();
        var unary = GetUnaryFromAssignment(assignment);
        _ = Assert.IsType<AwaitExpressionUnaryNode>(unary);
    }

    [Fact]
    public void Precedence_AsyncFoo_PlusBinaryOp_ParsesAsAsyncBindingToInvocation()
    {
        const string source = "class C { public void M() { var x = async foo() + 1; } }";
        var cu = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
        var block = methodMember.Method.Body.GetBlock();
        Assert.NotNull(block);

        var varDecl = block!.Statements[0] as VariableDeclarationStatementStatementNode;
        Assert.NotNull(varDecl);

        var inferred = varDecl!.VariableDeclaration as InferredVariableDeclarationVariableDeclarationStatementNode;
        Assert.NotNull(inferred);

        var assignment = inferred!.Initializer.AsAssignment();
        var additive = GetAdditiveFromAssignment(assignment);
        Assert.NotNull(additive);

        var leftUnary = GetUnaryFromAdditiveLeft(additive!);
        _ = Assert.IsType<AsyncExpressionUnaryNode>(leftUnary);

        Assert.NotNull(additive.Group0[^1].Right);
    }

    [Fact]
    public void Precedence_AwaitX_PlusBinaryOp_ParsesAsAwaitBindingToIdentifier()
    {
        const string source = "class C { public void M() { var z = await x + y; } }";
        var cu = ParsedSyntax.ParseFileOrFail(source, "test.mist");

        var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
        var block = methodMember.Method.Body.GetBlock();
        Assert.NotNull(block);

        var varDecl = block!.Statements[0] as VariableDeclarationStatementStatementNode;
        Assert.NotNull(varDecl);

        var inferred = varDecl!.VariableDeclaration as InferredVariableDeclarationVariableDeclarationStatementNode;
        Assert.NotNull(inferred);

        var assignment = inferred!.Initializer.AsAssignment();
        var additive = GetAdditiveFromAssignment(assignment);
        Assert.NotNull(additive);

        var leftUnary = GetUnaryFromAdditiveLeft(additive!);
        _ = Assert.IsType<AwaitExpressionUnaryNode>(leftUnary);

        Assert.NotNull(additive.Group0[^1].Right);
    }

    private static UnaryNode? GetUnaryFromAssignment(AssignmentNode assignment)
    {
        var additive = GetAdditiveFromAssignment(assignment);
        if(additive is null)
        {
            return null;
        }

        return GetUnaryFromAdditiveLeft(additive);
    }

    private static AdditiveNode? GetAdditiveFromAssignment(AssignmentNode assignment)
    {
        var logicalOr = assignment.Target.Left;
        var logicalAnd = logicalOr.Left;
        var equality = logicalAnd.Left;

        if(equality.Left is not RelationalComparisonRelationalNode relational)
        {
            return null;
        }

        return relational.Left.Left.Left.Left.Left;
    }

    private static UnaryNode? GetUnaryFromAdditiveLeft(AdditiveNode additive)
    {
        var multiplicative = additive.Left;
        return multiplicative.Left.UnwrapRange();
    }
}