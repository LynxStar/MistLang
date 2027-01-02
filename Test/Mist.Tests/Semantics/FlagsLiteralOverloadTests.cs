using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class FlagsLiteralOverloadTests
{
    private readonly FlagsFragments f = new();
    private readonly ClassType api = HandBuiltModel.Class("Api");

    public FlagsLiteralOverloadTests()
    {
        _ = f.Fragments.Local("api", api);
    }

    [Fact]
    public void AnEnclosingTrialReceivesTheRequestWithoutCommittingTheRetry()
    {
        var one = Declare(f.Access);
        _ = Declare(f.Text);
        var flags = f.Fragments.Binding.Flags;

        var (trial, wanted) = flags.Withhold(() => f.Fragments.Binding.Attempt(f.Fragments.Builder,
            (child, builder) => ExpressionBinder.BindExpression(
                ParsedSyntax.Expression("api.Pick([read])"), child, builder)));

        Assert.True(trial.Failed);
        Assert.True(wanted);
        Assert.False(flags.WasWanted);
        Assert.Same(one, Pick("[read]").Method);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnEmptyLiteralStillReachesTheOverloadThatTakesAnArray()
    {
        _ = Declare(f.Access);
        var many = Declare(f.Array(f.Text));

        var call = Pick("[]");

        Assert.Same(many, call.Method);
        _ = Assert.IsType<ArrayLiteralExpression>(call.Arguments[0]);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("one")]
    [InlineData("nested")]
    [InlineData("switch")]
    [InlineData("switch with an empty arm")]
    public void ALiteralNoOverloadTakesAsAnArrayReachesTheEnum(string form)
    {
        var one = Declare(f.Access);
        _ = Declare(f.Text);

        var call = Pick(form switch
        {
            "empty" => "[]",
            "one" => "[read]",
            "nested" => "[[read], write]",
            "switch" => "number switch { _ => [read], _ => [write, read] }",
            _ => "number switch { _ => [read], _ => [] }",
        });

        Assert.Same(one, call.Method);
        Assert.Same(f.Access, call.Arguments[0].Type);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheOtherArgumentsChooseBetweenTwoOverloadsThatTakeTheEnum()
    {
        var chosen = Declare(f.Access, f.Integer);
        _ = Declare(f.Access, f.Text);

        var call = Pick("[read]", "number");

        Assert.Same(chosen, call.Method);
        _ = Assert.IsType<FlagsLiteralExpression>(call.Arguments[0]);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void ALiteralAfterAnEmptySpreadIsStillTheArgumentItIsWrittenAs()
    {
        var chosen = Declare(f.Access);
        _ = f.Fragments.Local("none", new TupleType([]));

        var call = Pick("none...", "[read]");

        Assert.Same(chosen, call.Method);
        _ = Assert.IsType<FlagsLiteralExpression>(Assert.Single(call.Arguments));
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void TheEnumOfTheElementsChoosesBetweenTwoFlagsEnums()
    {
        _ = Declare(f.Access);
        var share = Declare(f.Share);

        Assert.Same(share, Pick("[shared]").Method);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnEmptyLiteralForTwoFlagsEnumsIsAmbiguous()
    {
        _ = Declare(f.Access);
        _ = Declare(f.Share);

        _ = Assert.IsType<ErrorExpression>(f.Bind(ParsedSyntax.Expression("api.Pick([])")));

        Assert.Equal(["MIST0386"], f.Errors);
    }

    [Theory]
    [InlineData("number")]
    [InlineData("mixed")]
    public void ALiteralThatCannotBeOneValueOfTheEnumKeepsTheErrorOfTheFirstChoice(string form)
    {
        _ = Declare(f.Access);
        _ = Declare(f.Text);
        var literal = form == "number" ? "[number]" : "[read, shared]";

        _ = Assert.IsType<ErrorExpression>(f.Bind(ParsedSyntax.Expression($"api.Pick({literal})")));

        _ = Assert.Single(f.Errors);
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    public void AConstructionFromALiteralNeedsAConstructorThatTakesIt(string primitive)
    {
        var key = HandBuiltModel.Class("Key");
        _ = GenericDefaultShapes.Constructor(key, f.Access);
        f.Built.Type(primitive).Assembly = MistAssembly.Ambient;
        var taking = Declare(key);
        _ = Declare(f.Built.Type(primitive));

        Assert.Same(taking, Pick("new([read])").Method);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void APrimitiveConstructedFromSomethingElseLeavesTheFirstChoiceStanding()
    {
        ((MistType)f.Text).Assembly = MistAssembly.Ambient;
        _ = GenericDefaultShapes.Constructor(f.Built.Type("String"), f.Integer);
        var many = Declare(f.Text, f.Array(f.Access));
        _ = Declare(f.Text, f.Access);

        Assert.Same(many, Pick("new(number)", "[]").Method);
        Assert.Empty(f.Errors);
    }

    [Fact]
    public void AnInferredTypeParameterReceivesAnArray()
    {
        var method = BindingFragments.Member(api, "Pick", f.Integer);
        method.ParametersList.Add(new Parameter("value", BindingFragments.Parameter(method, "T")));

        var call = Pick("[read]");

        _ = Assert.IsType<ArrayLiteralExpression>(call.Arguments[0]);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALambdaChoosesTheResultThatCanHoldItsLiteral(bool empty)
    {
        var one = Declare(Returning(f.Access));
        var many = Declare(Returning(f.Array(f.Text)));
        var lambda = empty ? "x => []" : "x => [read]";

        var call = Pick(lambda);

        Assert.Same(empty ? many : one, call.Method);
        Assert.Empty(f.Errors);
    }

    [Theory]
    [InlineData("array", "empty", false)]
    [InlineData("number", "empty", true)]
    [InlineData("number", "one", true)]
    [InlineData("function to an array", "lambda", false)]
    [InlineData("number", "lambda", true)]
    public void AnIndexIsTriedAgainstEachIndexerAsAnArrayFirst(string beside, string form, bool combines)
    {
        var taking = form == "lambda" ? Returning(f.Access) : f.Access;
        var other = beside switch { "array" => f.Array(f.Text), "number" => f.Integer, _ => Returning(f.Array(f.Text)) };
        api.IndexersList.Add(new Indexer(f.Text, [new Parameter("one", taking)], DeclarationFragments.Public) { DeclaringType = api });
        api.IndexersList.Add(new Indexer(f.Integer, [new Parameter("other", other)], DeclarationFragments.Public) { DeclaringType = api });
        var index = form switch
        {
            "empty" => "[]",
            "one" => "[read]",
            _ => "x => []",
        };

        var bound = Assert.IsType<IndexExpression>(f.Bind(ParsedSyntax.Expression($"api[{index}]")));

        Assert.Same(combines ? taking : other, bound.ParameterType);
        Assert.Empty(f.Errors);
    }

    private IMistType Returning(IMistType result)
    {
        return f.Built.Interner.GetOrCreateFunctionType([f.Integer], result, false);
    }

    private Method Declare(params IMistType[] parameters)
    {
        return BindingFragments.Member(api, "Pick", f.Integer, parameters);
    }

    private InvocationExpression Pick(params string[] arguments)
    {
        return Assert.IsType<InvocationExpression>(f.Bind(ParsedSyntax.Expression($"api.Pick({string.Join(", ", arguments)})")));
    }
}