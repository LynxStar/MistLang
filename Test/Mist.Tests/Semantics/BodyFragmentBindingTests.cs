using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class BodyFragmentBindingTests
{
    [Fact]
    public void EmptyMethodBody_BindsToEmptyStatementList()
    {
        var fragments = new BindingFragments();
        var method = new Method("Nothing", fragments.Built.Type("Void"), [], default)
        {
            Scope = fragments.Scope,
            Body = new Block(ParsedSyntax.Block("{ }")),
        };

        BodyBinder.BindDelegate(method, fragments.Builder);

        Assert.NotNull(method.Body);
        Assert.Empty(method.Body.Statements);
    }

    [Fact]
    public void BinaryOperator_BindsToBinaryExpression()
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        _ = fragments.Local("a", integer);
        var method = new Method("Sum", integer, [], default)
        {
            Scope = fragments.Scope,
            Body = new Block(ParsedSyntax.Block("{ return a + a; }")),
        };
        BodyBinder.BindDelegate(method, fragments.Builder);

        Assert.NotNull(method.Body);
        var returnStatement = Assert.IsType<ReturnStatement>(method.Body.Statements[^1]);
        var binary = Assert.IsType<BinaryExpression>(returnStatement.Value);
        Assert.Equal(BinaryOperatorKind.Add, binary.OperatorKind);
        _ = Assert.IsType<LocalReferenceExpression>(binary.Left);
        _ = Assert.IsType<LocalReferenceExpression>(binary.Right);
    }

    [Fact]
    public void ArrayLiteral_InfersElementTypeFromElements()
    {
        var fragments = new AllocationBindingFragments().Binding;
        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("var numbers = [1, 2, 3];"));

        var literal = Assert.IsType<ArrayLiteralExpression>(declaration.Initializer);
        Assert.Equal(3, literal.Elements.Count);
        Assert.Equal("Standard.Int32", literal.ElementType.FullyQualifiedName);

        AssertArrayOf("Standard.Int32", declaration.Local.Type);
    }

    [Fact]
    public void EmptyArrayLiteral_TakesElementTypeFromDeclaredType()
    {
        var fragments = new AllocationBindingFragments().Binding;
        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("int[] empty = [];"));

        var literal = Assert.IsType<ArrayLiteralExpression>(declaration.Initializer);
        Assert.Empty(literal.Elements);
        Assert.Equal("Standard.Int32", literal.ElementType.FullyQualifiedName);
    }

    [Fact]
    public void NestedArrayLiteral_InfersArrayAsTheElementType()
    {
        var fragments = new AllocationBindingFragments().Binding;
        var declaration = Assert.IsType<LocalDeclarationStatement>(fragments.BindStatement("var grid = [[1, 2], [3, 4]];"));

        var outer = Assert.IsType<ArrayLiteralExpression>(declaration.Initializer);
        Assert.Equal(2, outer.Elements.Count);

        AssertArrayOf("Standard.Int32", outer.ElementType);

        var first = Assert.IsType<ArrayLiteralExpression>(outer.Elements[0]);
        Assert.Equal("Standard.Int32", first.ElementType.FullyQualifiedName);

        var second = Assert.IsType<ArrayLiteralExpression>(outer.Elements[1]);
        Assert.Same(first.Type, second.Type);
    }

    private static void AssertArrayOf(string expectedElementFqn, IMistType type)
    {
        var constructed = Assert.IsType<ConstructedType>(type);
        Assert.Equal("Array<,>", constructed.Definition.Name);
        Assert.Equal(expectedElementFqn, constructed.TypeArguments[0].FullyQualifiedName);
    }
}