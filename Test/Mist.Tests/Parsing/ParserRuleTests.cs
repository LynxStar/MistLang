using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.Lexing.Contracts;
using Mist.Parsing.Contracts;

namespace Mist.Tests.Parsing;

/// Requirements: 2.1-2.11, 3.1-3.9, 4.1-4.8
[Trait("Tier", "2")]
public class ParserRuleTests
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

    [Fact]
    public void EmptyProgram_ParsesWithoutErrors()
    {
        var result = ParseSource("");
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void EmptyProgram_ReturnsResult()
    {
        var result = ParseSource("");
        Assert.NotNull(result);
        Assert.NotNull(result.Source);
        Assert.NotNull(result.Tokens);
    }

    [Fact]
    public void ProgramWithOnlyComments_ParsesWithoutErrors()
    {
        var source = "// This is a comment\n// Another comment\n";
        var result = ParseSource(source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void ProgramWithOnlyWhitespace_ParsesWithoutErrors()
    {
        var source = "   \t\n  \n  ";
        var result = ParseSource(source);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void OperatorPrecedence_MultiplicationBindsTighterThanAddition()
    {
        var source = "class T { public void M() { int x = 1 + 2 * 3; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode compilationUnit)
        {
            var typeDecl = compilationUnit.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            Assert.NotNull(typeDecl);
            var classDecl = typeDecl!.TypeBody;
            var methodMember = classDecl.Members[0] as MethodMemberMemberDeclarationNode;
            Assert.NotNull(methodMember);
            var method = methodMember!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as VariableDeclarationStatementStatementNode;
            Assert.NotNull(stmt);
            var varDecl = stmt!.VariableDeclaration as TypedVariableDeclarationVariableDeclarationStatementNode;
            Assert.NotNull(varDecl);

            var expr = varDecl!.Initializer;
            var assignment = expr.AsAssignment();
            var logicalOr = assignment.Target.Left;
            var logicalAnd = logicalOr.Left;
            var equality = logicalAnd.Left;
            var relational = (RelationalComparisonRelationalNode)equality.Left;
            var additive = relational.Left.Left.Left.Left.Left;

            Assert.Equal((int)TokenKind.PLUS, additive.Group0[^1].Operator.Kind);
            var multiplicative = additive.Group0[^1].Right;
            Assert.Equal((int)TokenKind.STAR, multiplicative.Group0[^1].Operator.Kind);
        }
    }

    [Fact]
    public void OperatorPrecedence_LogicalAndBindsTighterThanLogicalOr()
    {
        var source = "class T { public void M() { bool x = a || b && c; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode compilationUnit)
        {
            var typeDecl = compilationUnit.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var classDecl = typeDecl!.TypeBody;
            var methodMember = classDecl.Members[0] as MethodMemberMemberDeclarationNode;
            var method = methodMember!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as VariableDeclarationStatementStatementNode;
            var varDecl = stmt!.VariableDeclaration as TypedVariableDeclarationVariableDeclarationStatementNode;

            var expr = varDecl!.Initializer;
            var assignment = expr.AsAssignment();
            var logicalOr = assignment.Target.Left;

            _ = Assert.Single(logicalOr.LogicalAnds);
        }
    }

    [Fact]
    public void OperatorPrecedence_EqualityBindsTighterThanLogicalAnd()
    {
        var source = "class T { public void M() { bool x = a && b == c; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode compilationUnit)
        {
            var typeDecl = compilationUnit.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var classDecl = typeDecl!.TypeBody;
            var methodMember = classDecl.Members[0] as MethodMemberMemberDeclarationNode;
            var method = methodMember!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as VariableDeclarationStatementStatementNode;
            var varDecl = stmt!.VariableDeclaration as TypedVariableDeclarationVariableDeclarationStatementNode;

            var expr = varDecl!.Initializer;
            var assignment = expr.AsAssignment();
            var logicalOr = assignment.Target.Left;
            var logicalAnd = logicalOr.Left;

            var equality = Assert.Single(logicalAnd.Equalitys);
            Assert.Equal((int)TokenKind.EQUAL_EQUAL, equality.Group0[^1].Operator.Kind);
        }
    }

    [Fact]
    public void IfStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { if (true) { } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as IfStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.IfStatement.Condition);
            Assert.NotNull(stmt.IfStatement.ThenBranch);
            Assert.Null(stmt.IfStatement.ElseBranch);
        }
    }

    [Fact]
    public void IfElseStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { if (true) { } else { } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as IfStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.IfStatement.ElseBranch);
            _ = Assert.IsType<ElseBlockElseClauseNode>(stmt.IfStatement.ElseBranch);
        }
    }

    [Fact]
    public void WhileStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { while (true) { } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as WhileStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.WhileStatement.Condition);
            Assert.NotNull(stmt.WhileStatement.Body);
        }
    }

    [Fact]
    public void ForStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { for (int i = 0; i < 10; i) { } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as ForStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.ForStatement.Initializer);
            Assert.NotNull(stmt.ForStatement.Condition);
            Assert.NotNull(stmt.ForStatement.Iterator);
            Assert.NotNull(stmt.ForStatement.Body);
        }
    }

    [Fact]
    public void ForeachStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { foreach (int item in items) { } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as ForeachStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.ForeachStatement.GetTypeOrNull());
            Assert.NotNull(stmt.ForeachStatement.GetCollection());
            Assert.NotNull(stmt.ForeachStatement.GetBody());
        }
    }

    [Fact]
    public void ReturnStatement_WithValue_ParsesCorrectly()
    {
        var source = "class T { public int M() { return 42; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as ReturnStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.NotNull(stmt!.ReturnStatement.Value);
        }
    }

    [Fact]
    public void ReturnStatement_WithoutValue_ParsesCorrectly()
    {
        var source = "class T { public void M() { return; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as ReturnStatementStatementNode;
            Assert.NotNull(stmt);
            Assert.Null(stmt!.ReturnStatement.Value);
        }
    }

    [Fact]
    public void BreakStatement_ParsesCorrectly()
    {
        var source = "class T { public void M() { while (true) { break; } } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var whileStmt = method.Body.GetBlock()!.Statements[0] as WhileStatementStatementNode;
            Assert.NotNull(whileStmt);
            var breakStmt = whileStmt!.WhileStatement.Body.Statements[0] as BreakStatementStatementNode;
            Assert.NotNull(breakStmt);
        }
    }

    [Fact]
    public void VariableDeclaration_WithExplicitType_ParsesCorrectly()
    {
        var source = "class T { public void M() { int x = 42; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as VariableDeclarationStatementStatementNode;
            Assert.NotNull(stmt);
            _ = Assert.IsType<TypedVariableDeclarationVariableDeclarationStatementNode>(stmt!.VariableDeclaration);
        }
    }

    [Fact]
    public void VariableDeclaration_WithVar_ParsesCorrectly()
    {
        var source = "class T { public void M() { var x = 42; } }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            var typeDecl = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            var method = (typeDecl!.TypeBody.Members[0] as MethodMemberMemberDeclarationNode)!.Method;
            var stmt = method.Body.GetBlock()!.Statements[0] as VariableDeclarationStatementStatementNode;
            Assert.NotNull(stmt);
            _ = Assert.IsType<InferredVariableDeclarationVariableDeclarationStatementNode>(stmt!.VariableDeclaration);
        }
    }

    [Fact]
    public void ClassDeclaration_ParsesCorrectly()
    {
        var source = "class Foo { }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            _ = Assert.Single(cu.GetTypes());
            _ = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
            var classType = cu.GetTypes()[0] as BodyTypeTypeDeclarationNode;
            Assert.Equal("Foo", classType!.TypeBody.Name.Lexeme);
        }
    }

    [Fact]
    public void StructDeclaration_ParsesCorrectly()
    {
        var source = "struct Bar { }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            _ = Assert.Single(cu.GetTypes());
            _ = Assert.IsType<BodyTypeTypeDeclarationNode>(cu.GetTypes()[0]);
        }
    }

    [Fact]
    public void NamespaceDeclaration_FileScoped_ParsesCorrectly()
    {
        var source = "namespace MyApp; class Foo { }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            Assert.NotNull(cu.GetNamespace());
            _ = Assert.IsType<FileScopedNamespaceNamespaceDeclarationNode>(cu.GetNamespace());
        }
    }

    [Fact]
    public void UsingDeclaration_ParsesCorrectly()
    {
        var source = "using System; class Foo { }";
        var result = ParseSource(source);

        if(result.Root is CompilationUnitNode cu)
        {
            _ = Assert.Single(cu.Usings);
        }
    }
}