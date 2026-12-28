using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StructuredContextBindingTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void EachDeclarationScopesTheTail(int count, bool typed)
    {
        string[] names = ["a", "b", "c"];
        string[] types = ["String", "Int32", "Boolean"];
        PrimaryNode[] values =
        [
            new StringLiteralExpressionPrimaryNode { StringLiteral = Token("\"x\"") },
            new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = Token("1") },
            new TrueLiteralExpressionPrimaryNode(),
        ];
        var statements = new List<StatementNode>();
        for(var i = 0; i < count; i++)
        {
            var value = Expression(values[i]);
            statements.Add(i == 0 && !typed
                ? new WithVarDeclarationStatementStatementNode
                {
                    WithVarDeclaration = new WithVarDeclarationStatementNode { Name = Token(names[i]), Initializer = value },
                }
                : new WithTypedDeclarationStatementStatementNode
                {
                    WithTypedDeclaration = new WithTypedDeclarationStatementNode { Name = Token(names[i]), Type = TypeName(types[i]), Initializer = value },
                });
        }

        statements.Add(new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new TypedVariableDeclarationVariableDeclarationStatementNode
            {
                Type = TypeName(types[count - 1]),
                Name = Token("r"),
                Initializer = Expression(Identifier(names[count - 1])),
            },
        });

        var scope = Bind(statements);
        for(var i = 0; i < count; i++)
        {
            Assert.Equal(names[i], scope.Binding?.Name);
            Assert.Same(f.Built.Type(types[i]), scope.KeyType);
            if(i + 1 < count)
            {
                scope = Assert.IsType<WithBlockStatement>(Assert.Single(scope.Body.Statements));
            }
        }

        var read = Assert.IsType<LocalDeclarationStatement>(Assert.Single(scope.Body.Statements));
        Assert.Same(scope.Binding, Assert.IsType<LocalReferenceExpression>(read.Initializer).Local);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscardAndPushIntroduceNoLocal(bool discard)
    {
        var shape = new AbstractType("Shape", "Probe", f.Types, null, null);
        var circle = HandBuiltModel.Class("Circle");
        circle.BaseAbstractTypes.Add(shape);
        f.Register(shape);
        f.Register(circle);
        var value = Expression(new ObjectCreationExpressionPrimaryNode { Type = Name("Circle") });
        StatementNode statement = discard
            ? new WithDiscardDeclarationStatementStatementNode
            {
                WithDiscardDeclaration = new WithDiscardDeclarationStatementNode { Type = TypeName("Shape"), Initializer = value },
            }
            : new WithPushStatementStatementNode { WithPushStatement = new WithPushStatementNode { Value = value } };

        var scope = Bind([statement]);

        Assert.Same(discard ? shape : circle, scope.KeyType);
        Assert.Same(circle, scope.Value.Type);
        Assert.Null(scope.Binding);
    }

    private WithBlockStatement Bind(IReadOnlyList<StatementNode> statements)
    {
        var body = BodyBinder.BindStatementList(new BlockNode(), statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.Admitted);
        return Assert.IsType<WithBlockStatement>(Assert.Single(body.Statements));
    }
}