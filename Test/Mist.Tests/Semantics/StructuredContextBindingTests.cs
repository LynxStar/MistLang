using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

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
        string[] values = ["\"x\"", "1", "true"];
        var statements = new List<string>();
        for(var i = 0; i < count; i++)
        {
            var type = i == 0 && !typed ? "var" : types[i];
            statements.Add($"with {type} {names[i]} = {values[i]};");
        }

        statements.Add($"{types[count - 1]} r = {names[count - 1]};");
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
        var statement = discard ? "with Shape _ = new Circle();" : "with new Circle();";

        var scope = Bind([statement]);

        Assert.Same(discard ? shape : circle, scope.KeyType);
        Assert.Same(circle, scope.Value.Type);
        Assert.Null(scope.Binding);
    }

    private WithBlockStatement Bind(IReadOnlyList<string> statements)
    {
        var block = ParsedSyntax.Parse($"{{ {string.Join(" ", statements)} }}", MistParser.WithPositions.ParseBlock);
        var body = BodyBinder.BindStatementList(block, block.Statements, f.Scope, f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.Admitted);
        return Assert.IsType<WithBlockStatement>(Assert.Single(body.Statements));
    }
}