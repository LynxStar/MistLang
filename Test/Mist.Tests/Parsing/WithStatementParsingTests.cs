using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

/// Requirements: 1.5, 1.6, 1.7, 1.8, 2.3, 3.3, 13.1, 13.3
[Trait("Tier", "2")]
public class WithStatementParsingTests
{
    private static readonly ILexer Lexer = new Mist.Lexing.MistLexer();
    private static readonly IParser Parser = new Mist.Parsing.MistParser();

    private static ParseResult ParseSource(string source)
    {
        var sourceText = new Mist.Common.Source.SourceText("test.mist", source);
        var bag = new DiagnosticBag();
        var tokens = Lexer.Lex(sourceText, bag);
        return Parser.Parse(tokens, bag);
    }

    private static StatementNode? GetFirstStatement(ParseResult result)
    {
        if(result.Root is not CompilationUnitNode cu)
        {
            return null;
        }

        if(cu.GetTypes()[0] is not BodyTypeTypeDeclarationNode typeDecl)
        {
            return null;
        }

        if(typeDecl.TypeBody.Members[0] is not MethodMemberMemberDeclarationNode methodMember)
        {
            return null;
        }

        var block = methodMember.Method.Body.GetBlock();
        if(block is null || block.Statements.Length == 0)
        {
            return null;
        }

        return block.Statements[0];
    }

    [Fact]
    public void WithVarDeclaration_ParsesCorrectly()
    {
        var source = "class T { public void M() { with var x = 42; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withVarStmt = Assert.IsType<WithVarDeclarationStatementStatementNode>(stmt);
        Assert.Equal("x", withVarStmt.WithVarDeclaration.Name.Lexeme);
        Assert.NotNull(withVarStmt.WithVarDeclaration.Initializer);
    }

    [Fact]
    public void WithVarDeclaration_WithComplexExpression_ParsesCorrectly()
    {
        var source = "class T { public void M() { with var ctx = new MyContext(); } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        _ = Assert.IsType<WithVarDeclarationStatementStatementNode>(stmt);
    }

    [Fact]
    public void WithTypedDeclaration_ParsesCorrectly()
    {
        var source = "class T { public void M() { with MyType x = 42; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withTypedStmt = Assert.IsType<WithTypedDeclarationStatementStatementNode>(stmt);
        Assert.Equal("x", withTypedStmt.WithTypedDeclaration.Name.Lexeme);
        Assert.NotNull(withTypedStmt.WithTypedDeclaration.Type);
        Assert.NotNull(withTypedStmt.WithTypedDeclaration.Initializer);
    }

    [Fact]
    public void WithTypedDeclaration_PrimitiveType_ParsesCorrectly()
    {
        var source = "class T { public void M() { with int count = 5; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withTypedStmt = Assert.IsType<WithTypedDeclarationStatementStatementNode>(stmt);
        Assert.Equal("count", withTypedStmt.WithTypedDeclaration.Name.Lexeme);
        _ = Assert.IsType<PrimitiveSingleTypeRefSingleTypeRefNode>(withTypedStmt.WithTypedDeclaration.Type.First);
    }

    [Fact]
    public void WithDiscardDeclaration_ParsesCorrectly()
    {
        var source = "class T { public void M() { with MyType _ = 42; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withDiscardStmt = Assert.IsType<WithDiscardDeclarationStatementStatementNode>(stmt);
        Assert.NotNull(withDiscardStmt.WithDiscardDeclaration.Type);
        Assert.NotNull(withDiscardStmt.WithDiscardDeclaration.Initializer);
    }

    [Fact]
    public void WithDiscardDeclaration_PrimitiveType_ParsesCorrectly()
    {
        var source = "class T { public void M() { with string _ = \"hello\"; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        _ = Assert.IsType<WithDiscardDeclarationStatementStatementNode>(stmt);
    }

    [Fact]
    public void WithPushStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { with someExpr; } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withPushStmt = Assert.IsType<WithPushStatementStatementNode>(stmt);
        Assert.NotNull(withPushStmt.WithPushStatement.Value);
    }

    [Fact]
    public void WithPushStatement_MethodCall_ParsesCorrectly()
    {
        var source = "class T { public void M() { with getContext(); } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        _ = Assert.IsType<WithPushStatementStatementNode>(stmt);
    }

    [Fact]
    public void WithBlockStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { with(someExpr) { } } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withBlockStmt = Assert.IsType<WithBlockStatementStatementNode>(stmt);
        Assert.NotNull(withBlockStmt.WithBlockStatement.Expression);
        Assert.NotNull(withBlockStmt.WithBlockStatement.Body);
    }

    [Fact]
    public void WithBlockStatement_WithBody_ParsesCorrectly()
    {
        var source = "class T { public void M() { with(ctx) { int x = 1; } } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        var stmt = GetFirstStatement(result);
        var withBlockStmt = Assert.IsType<WithBlockStatementStatementNode>(stmt);
        Assert.NotNull(withBlockStmt.WithBlockStatement.Body);
        _ = Assert.Single(withBlockStmt.WithBlockStatement.Body.Statements);
    }

    [Fact]
    public void MethodWithClause_ParsesCorrectly()
    {
        var source = "class T { public void M() with MyType ctx { } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
            var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
            var method = methodMember.Method;

            _ = Assert.Single(method.WithClauses);
            var clause = Assert.IsType<ContextWithClauseWithClauseNode>(method.WithClauses[0]);
            Assert.NotNull(clause.Type);
            Assert.Equal("ctx", clause.Name.Lexeme);
        }
    }

    [Fact]
    public void MethodWithMultipleClauses_ParsesCorrectly()
    {
        var source = "class T { public void M() with MyType ctx with OtherType other { } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
            var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(typeDecl.TypeBody.Members[0]);
            var method = methodMember.Method;

            Assert.Equal(2, method.WithClauses.Length);
            Assert.Equal("ctx", method.WithClauses[0] is ContextWithClauseWithClauseNode ctx0 ? ctx0.Name.Lexeme : "");
            Assert.Equal("other", method.WithClauses[1] is ContextWithClauseWithClauseNode ctx1 ? ctx1.Name.Lexeme : "");
        }
    }

    [Fact]
    public void AbstractMethodWithClause_ParsesCorrectly()
    {
        var source = "abstract I { void M() with MyType ctx; }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
            var methodMember = Assert.IsType<MethodMemberMemberDeclarationNode>(
                typeDecl.TypeBody.Members[0]);
            var method = methodMember.Method;

            _ = Assert.Single(method.WithClauses);
            Assert.Equal("ctx", method.WithClauses[0] is ContextWithClauseWithClauseNode ctx0 ? ctx0.Name.Lexeme : "");
        }
    }

    [Fact]
    public void ConstructorWithClause_ParsesCorrectly()
    {
        var source = "class T { T() with MyType ctx { } }";
        var result = ParseSource(source);

        Assert.Empty(result.Diagnostics);
        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
            var ctorMember = Assert.IsType<ConstructorMemberMemberDeclarationNode>(
                typeDecl.TypeBody.Members[0]);
            var ctor = ctorMember.Constructor;

            _ = Assert.Single(ctor.WithClauses);
            Assert.Equal("ctx", ctor.WithClauses[0] is ContextWithClauseWithClauseNode ctx0 ? ctx0.Name.Lexeme : "");
        }
    }

}