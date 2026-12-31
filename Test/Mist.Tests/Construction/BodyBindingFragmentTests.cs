using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class BodyBindingFragmentTests
{
    [Fact]
    public void TypedLocalDeclarationAndReturn_BindsToResolvedStatements()
    {
        var fragments = new BindingFragments();
        fragments.Binding.ReturnType = fragments.Built.Type("Int32");
        var statements = fragments.BindStatements("int x = 42; return x;").Statements;

        Assert.Equal(2, statements.Count);

        var declaration = Assert.IsType<LocalDeclarationStatement>(statements[0]);
        Assert.Equal("x", declaration.Local.Name);
        Assert.Equal("Standard.Int32", declaration.Local.Type.FullyQualifiedName);
        var literal = Assert.IsType<LiteralExpression>(declaration.Initializer);
        Assert.Equal(42, literal.Value);
        Assert.Equal("Standard.Int32", literal.Type.FullyQualifiedName);

        var returnStatement = Assert.IsType<ReturnStatement>(statements[1]);
        var reference = Assert.IsType<LocalReferenceExpression>(returnStatement.Value);
        Assert.Same(declaration.Local, reference.Local);
        Assert.Equal("Standard.Int32", reference.Type.FullyQualifiedName);
    }

    [Fact]
    public void SimpliestSample_BindsWithNoSentinels()
    {
        var types = new TypeResolutionFragments();
        _ = types.RegisterArray();
        var fragments = types.Binding;
        var console = new ClassType("Console", "Standard", fragments.Types, null, null);
        fragments.Register(console);
        _ = CallFragments.Method(console, "WriteLine", fragments.Built.Type("Void"), true, fragments.Built.Type("String"));
        var assembly = fragments.Built.Model.AddSelfAssembly("Simpliest");
        var program = fragments.BuildClass("Program", """
            public class Program
            {
                public static void Main(string[] args) { RunDemo(); }
                public static void RunDemo() { Console.WriteLine("General KENOBI!"); }
            }
            """, assembly);
        MemberBinder.BindAll([program], fragments.Builder);

        var main = Assert.Single(program.MethodsList, method => method.Name == "Main");
        var runDemo = Assert.Single(program.MethodsList, method => method.Name == "RunDemo");
        Assert.NotNull(main.Body);
        Assert.NotNull(runDemo.Body);
        _ = Assert.IsType<ExpressionStatement>(Assert.Single(main.Body.Statements));
        _ = Assert.IsType<ExpressionStatement>(Assert.Single(runDemo.Body.Statements));
        AssertNoSentinels(main.Body);
        AssertNoSentinels(runDemo.Body);
    }

    /// <summary>
    /// A three-element array literal and a <c>int[3]</c> type annotation must produce the SAME
    /// interned type instance. The interner keys type arguments by reference identity, so this holds
    /// only if <c>LiteralBinder</c> (from an element count) and <c>ScopeResolver.ResolveArrayType</c>
    /// (from a rank suffix) lift the length through the same call with the same Mist type and the
    /// same boxed value.
    /// </summary>
    [Fact]
    public void ArrayLiteral_AndSizedArrayAnnotation_ShareOneInternedType()
    {
        var fixture = new RuntimeSlotFragments();
        _ = fixture.Array();
        var statements = fixture.Binding.BindStatements("var fromLiteral = [6, 7, 8]; int[3] fromAnnotation = default;").Statements;

        var literalDeclaration = Assert.IsType<LocalDeclarationStatement>(statements[0]);
        var annotationDeclaration = Assert.IsType<LocalDeclarationStatement>(statements[1]);

        var literal = Assert.IsType<ArrayLiteralExpression>(literalDeclaration.Initializer);
        Assert.Equal(3, literal.Elements.Count);

        Assert.Same(literalDeclaration.Local.Type, annotationDeclaration.Local.Type);
    }

    private static void AssertNoSentinels(Block block)
    {
        foreach(var statement in block.Statements)
        {
            Assert.IsNotType<UnsupportedStatement>(statement);

            switch(statement)
            {
                case LocalDeclarationStatement decl:
                    if(decl.Initializer is not null)
                    {
                        AssertExpressionResolved(decl.Initializer);
                    }

                    break;
                case ReturnStatement ret:
                    if(ret.Value is not null)
                    {
                        AssertExpressionResolved(ret.Value);
                    }

                    break;
                case ExpressionStatement exprStmt:
                    AssertExpressionResolved(exprStmt.Expression);
                    break;
                case Block nested:
                    AssertNoSentinels(nested);
                    break;
            }
        }
    }

    private static void AssertExpressionResolved(Expression expr)
    {
        Assert.IsNotType<UnresolvedExpression>(expr);
        Assert.IsNotType<ErrorExpression>(expr);

        switch(expr)
        {
            case InvocationExpression invocation:
                AssertExpressionResolved(invocation.Receiver);
                foreach(var arg in invocation.Arguments)
                {
                    AssertExpressionResolved(arg);
                }

                break;
            case MemberAccessExpression memberAccess:
                AssertExpressionResolved(memberAccess.Receiver);
                break;
        }
    }
}