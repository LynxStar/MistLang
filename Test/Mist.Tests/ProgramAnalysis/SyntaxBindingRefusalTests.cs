using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SyntaxBindingRefusalTests
{
    [Theory]
    [InlineData("local-function-generic", "MIST0370")]
    [InlineData("local-function-with-sealed-modifier", "MIST0369")]
    [InlineData("duplicate-local-function", "MIST0368")]
    [InlineData("local-after-local-function-of-the-same-name", "MIST0367")]
    [InlineData("abstract-constructed", "MIST0417")]
    [InlineData("anonymous-member-with-no-name", "MIST0416")]
    [InlineData("from-end-index-into-an-uncountable-receiver", "MIST0355")]
    [InlineData("list-pattern-over-an-uncountable-receiver", "MIST0355")]
    public void BinderRefusesTheOriginalSyntaxShape(string refusal, string diagnosticId)
    {
        var f = new BindingFragments();
        if(refusal is "local-function-generic" or "local-function-with-sealed-modifier" or "duplicate-local-function" or "local-after-local-function-of-the-same-name")
        {
            var declaration = refusal switch
            {
                "local-function-generic" => "Int32 Twice<T>(Int32 x) { }",
                "local-function-with-sealed-modifier" => "sealed Int32 Twice(Int32 x) { }",
                _ => "Int32 Twice(Int32 x) { }",
            };
            var body = refusal == "duplicate-local-function" ? $"{{ {declaration} {declaration} }}" : $"{{ {declaration} }}";
            LocalFunctionBinder.Declare(ParsedSyntax.Block(body).Statements, f.Binding, f.Builder);
            if(refusal == "local-after-local-function-of-the-same-name")
            {
                _ = StatementBinder.BindStatement(ParsedSyntax.Statement("var Twice = 1;"), f.Binding, f.Builder);
            }
            else
            {
                _ = PostfixBinder.BindPostfix(ParsedSyntax.Postfix("Twice(2)"), f.Binding, f.Builder);
            }
        }
        else if(refusal == "abstract-constructed")
        {
            f.Register(new AbstractType("Shape", "Probe", f.Types, null, null));
            var creation = ParsedSyntax.Parse("new Shape()", MistParser.WithPositions.ParsePrimary);
            _ = Assert.IsType<ErrorExpression>(ExpressionBinder.BindPrimary(creation, f.Binding, f.Builder));
        }
        else if(refusal == "anonymous-member-with-no-name")
        {
            var anonymous = (AnonymousTypeExpressionPrimaryNode)ParsedSyntax.Parse("new { Make() }", MistParser.WithPositions.ParsePrimary);
            _ = Assert.IsType<ErrorExpression>(AnonymousObjectBinder.Bind(anonymous, f.Binding, f.Builder));
        }
        else
        {
            var shelf = HandBuiltModel.Class("Shelf");
            shelf.IndexersList.Add(new Indexer(f.Built.Type("Int32"), [new Parameter("slot", f.Built.Type("Int32"))], DeclarationFragments.Public)
            {
                DeclaringType = shelf,
                Getter = new PropertyAccessor { IsAuto = true },
            });
            _ = f.Local("shelf", shelf);
            if(refusal == "from-end-index-into-an-uncountable-receiver")
            {
                _ = Assert.IsType<IndexExpression>(PostfixBinder.BindPostfix(ParsedSyntax.Postfix("shelf[^1]"), f.Binding, f.Builder));
            }
            else
            {
                var pattern = ParsedSyntax.Parse("[var only]", MistParser.WithPositions.ParsePattern);
                var bound = Assert.IsType<ListPattern>(PatternBinder.Bind(pattern, shelf, f.Binding, f.Builder));
                _ = Assert.Single(bound.Elements);
            }
        }

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        if(refusal == "local-after-local-function-of-the-same-name")
        {
            Assert.Equal("fragment.mist", diagnostic.Location.Path);
        }
        else
        {
            var column = refusal switch
            {
                "local-function-generic" or "local-function-with-sealed-modifier" => 3,
                "duplicate-local-function" => 28,
                "anonymous-member-with-no-name" => 7,
                "from-end-index-into-an-uncountable-receiver" => 6,
                _ => 1,
            };
            Assert.Equal(column, diagnostic.Position().Start.Column);
        }
    }
}