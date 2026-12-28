using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FlagsFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ArrayLiteralOverloadTests
{
    private readonly FlagsFragments f = new();
    private readonly ClassType api = HandBuiltModel.Class("Api");

    private IMistType Wide => f.Built.Type("Int64");

    public ArrayLiteralOverloadTests()
    {
        _ = f.Fragments.Local("api", api);
        _ = f.Fragments.Local("text", f.Text);
    }

    [Theory]
    [InlineData("widened")]
    [InlineData("nested")]
    [InlineData("nested beside an empty one")]
    [InlineData("no common type")]
    [InlineData("nested without a common type")]
    [InlineData("lambda")]
    [InlineData("parenthesized")]
    public void ALiteralTakesItsElementTypeFromTheOverloadThatAloneTakesItsElements(string form)
    {
        var either = f.Union(f.Integer, f.Text);
        var element = form switch
        {
            "nested" or "nested beside an empty one" => f.Array(f.Integer),
            "no common type" => either,
            "nested without a common type" => f.Array(either),
            "lambda" => f.Built.Interner.GetOrCreateFunctionType([f.Integer], Wide, false),
            _ => Wide,
        };
        var chosen = Declare(f.Array(element));
        _ = Declare(f.Text);

        var call = Pick(form switch
        {
            "nested" => Literal(Literal(Local("number")), Literal(Local("number"))),
            "nested beside an empty one" => Literal(Literal(Local("number")), Literal()),
            "no common type" => Literal(Local("number"), Local("text")),
            "nested without a common type" => Literal(Literal(Local("number"), Local("text")), Literal(Local("number"))),
            "lambda" => Literal(new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Local("number")) }),
            "parenthesized" => BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = Literal(Local("number")) }),
            _ => Literal(Local("number")),
        });

        Assert.Same(chosen, call.Method);
        var literal = Assert.IsType<ArrayLiteralExpression>(Assert.Single(call.Arguments));
        Assert.Same(element, literal.ElementType);
        Assert.All(literal.Elements.OfType<ArrayLiteralExpression>(), nested => Assert.Same(((ConstructedType)element).TypeArguments[0], nested.ElementType));
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("Int64")]
    [InlineData("Byte")]
    public void AParamsCandidateLeftAloneAfterInferenceCanRetypeTheWholeLiteral(string name)
    {
        var element = f.Built.Type(name);
        var collection = f.Array(element);
        var chosen = Declare(collection);
        chosen.ParametersList[0].IsFlattened = true;
        _ = BindingFragments.Parameter(Declare(f.Text), "T");

        var value = name == "Byte"
            ? BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("1") })
            : Local("number");
        var call = Pick(Literal(value));

        Assert.Same(chosen, call.Method);
        Assert.False(call.Form!.Value.Expanded);
        Assert.Same(collection, Assert.Single(call.Form.Value.Arguments).Target);
        Assert.Same(element, Assert.IsType<ArrayLiteralExpression>(Assert.Single(call.Arguments)).ElementType);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnIndexerTakesALiteralAsAMethodDoes()
    {
        api.IndexersList.Add(new Indexer(f.Text, [new Parameter("one", f.Text)], DeclarationFragments.Public) { DeclaringType = api });
        api.IndexersList.Add(new Indexer(f.Integer, [new Parameter("other", f.Array(Wide))], DeclarationFragments.Public) { DeclaringType = api });

        var bound = Assert.IsType<IndexExpression>(f.Bind(Local("api", Index(Literal(Local("number"))))));

        Assert.Same(f.Integer, bound.Type);
        Assert.Same(Wide, Assert.IsType<ArrayLiteralExpression>(bound.Index).ElementType);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("its own type")]
    [InlineData("a wider type")]
    public void AnOverloadThatTakesTheLiteralAsItIsTypedIsChosenFirst(string beside)
    {
        var chosen = Declare(beside == "its own type" ? f.Array(f.Integer) : f.Built.Interner.GetOrCreateUnionType([f.Array(f.Integer), f.Text]));
        _ = Declare(f.Array(Wide));

        var call = Pick(Literal(Local("number")));

        Assert.Same(chosen, call.Method);
        Assert.Same(f.Integer, Assert.IsType<ArrayLiteralExpression>(call.Arguments[0]).ElementType);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void WhereSeveralLiteralsAreOpenOneThatKeepsItsOwnElementTypeIsStillBetter()
    {
        _ = Declare(f.Array(Wide), f.Array(Wide));
        var chosen = Declare(f.Array(f.Integer), f.Array(Wide));

        Assert.Same(chosen, Pick(Literal(Local("number")), Literal(Local("number"))).Method);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("text", "MIST0390")]
    [InlineData("both", "MIST0376")]
    [InlineData("lambda", "MIST0360")]
    public void ALiteralNoOverloadTakesIsRefusedOnce(string form, string expected)
    {
        _ = Declare(f.Array(Wide));
        _ = Declare(f.Text);

        _ = Assert.IsType<ErrorExpression>(f.Bind(Local("api", Call("Pick", form switch
        {
            "text" => Literal(Local("text")),
            "both" => Literal(Local("number"), Local("text")),
            _ => Literal(new LambdaFormExpressionNode { Lambda = BindingFragments.Lambda(Local("number")) }),
        }))));

        Assert.Equal([expected], f.Errors);
    }

    private Method Declare(params IMistType[] parameters)
    {
        return BindingFragments.Member(api, "Pick", f.Integer, parameters);
    }

    private InvocationExpression Pick(params ExpressionNode[] arguments)
    {
        return Assert.IsType<InvocationExpression>(f.Bind(Local("api", Call("Pick", arguments))));
    }
}