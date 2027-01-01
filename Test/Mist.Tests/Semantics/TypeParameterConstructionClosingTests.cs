using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionClosingTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("target-default")]
    [InlineData("parameterless")]
    [InlineData("parameterized")]
    public void BindingKeepsTheTypeParameterOnTheBoundExpression(string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var scope = new MethodScope(f.Types);
        var parameter = new TypeParameter("T", 0, scope, null);
        scope.DeclareType("T", parameter);
        var empty = new ConstructorConstraint([]);
        var integerConstructor = new ConstructorConstraint([integer]);
        parameter.ConstraintsList.AddRange([empty, integerConstructor, new ConstructorConstraint([f.Built.Type("String")])]);
        var binding = new BindingContext(new BodyScope(scope), returnType: null);
        binding.Scope.DeclareLocal(new LocalVariable("value", integer), HandBuiltModel.Node(), f.Diagnostics);

        var syntax = ParsedSyntax.Postfix(kind switch
        {
            "default" => "default(T)",
            "target-default" => "default",
            "parameterless" => "new T()",
            _ => "new T(value)",
        });

        using(binding.PushTargetType(parameter))
        {
            var result = PostfixBinder.BindPostfix(syntax, binding, f.Builder);
            Assert.Same(parameter, result.Type);
            Assert.Same(syntax.Target, result.Node);
            if(kind is "default" or "target-default")
            {
                _ = Assert.IsType<DefaultExpression>(result);
            }
            else
            {
                _ = Assert.IsType<NewExpression>(result);
            }
        }
    }

    [Fact]
    public void ATakeCarriesTheTypeParameterInItsReplacement()
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        _ = f.Local("value", parameter);
        var take = Assert.IsType<InferredTakeDeclarationTakeDeclarationStatementNode>(
            ParsedSyntax.Parse("var taken := value;", MistParser.WithPositions.ParseTakeDeclarationStatement));

        var statement = ExchangeBinder.BindDeclaration(take, f.Binding, f.Builder);

        var replace = Assert.IsType<ReplaceExpression>(statement.Initializer);
        var fallback = Assert.IsType<DefaultExpression>(replace.Value);
        Assert.Same(parameter, fallback.Type);
        Assert.Same(take.Source, fallback.Node);
    }
}