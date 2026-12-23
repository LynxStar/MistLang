using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ArrayLiteralArgumentInferenceTests
{
    [Theory]
    [InlineData("plain")]
    [InlineData("parenthesized")]
    [InlineData("nested")]
    public void AnArrayLiteralInfersTheElementTypeFromItsElements(string form)
    {
        var fragments = new BindingFragments();
        var (method, parameter) = Generic(fragments);
        var resolver = fragments.Builder.Resolver;
        var slot = resolver.ConstructArray(parameter, length: null);
        method.ParametersList.Add(new Parameter("items", form == "nested" ? resolver.ConstructArray(slot, length: null) : slot));
        var literal = Literal(BindingFragments.Identifier("n"));
        PrimaryNode argument = form switch
        {
            "parenthesized" => new ParenthesizedExpressionPrimaryNode { Inner = BindingFragments.Expression(literal) },
            "nested" => Literal(literal),
            _ => literal,
        };

        var call = BindCall(fragments, argument);

        Assert.Same(method, call.Method);
        Assert.Equal([fragments.Built.Type("Int32")], Assert.IsType<MemberAccessExpression>(call.Receiver).TypeArguments);
        Assert.Empty(fragments.Diagnostics.Admitted);
    }

    [Fact]
    public void AnElementTypeThatNamesNoInferredParameterStillTargetsTheElements()
    {
        var fragments = new BindingFragments();
        var (method, parameter) = Generic(fragments);
        var wide = fragments.Built.Type("Int64");
        method.ParametersList.Add(new Parameter("items", fragments.Built.Interner.GetOrCreateConstructedType(fragments.Built.Type("Array<,>"), [wide, parameter])));

        var call = BindCall(fragments, Literal(BindingFragments.Identifier("n")));

        Assert.Same(wide, Assert.IsType<ArrayLiteralExpression>(Assert.Single(call.Arguments)).ElementType);
        Assert.Empty(fragments.Diagnostics.Admitted);
    }

    private static (Method Method, TypeParameter Parameter) Generic(BindingFragments fragments)
    {
        fragments.Register(fragments.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var method = BindingFragments.Member(owner, "Pick", fragments.Built.Type("Int32"));
        _ = fragments.Local("api", owner);
        _ = fragments.Local("n", fragments.Built.Type("Int32"));
        return (method, BindingFragments.Parameter(method, "K"));
    }

    private static ArrayLiteralExpressionPrimaryNode Literal(PrimaryNode element)
    {
        var literal = BindingFragments.At<ArrayLiteralExpressionPrimaryNode>();
        literal.Elements = new ArrayElementListNode { First = BindingFragments.Expression(element) };
        return literal;
    }

    private static InvocationExpression BindCall(BindingFragments fragments, PrimaryNode argument)
    {
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Pick");
        call.Arguments = BindingFragments.Arguments(BindingFragments.Expression(argument));
        return Assert.IsType<InvocationExpression>(fragments.Bind(BindingFragments.Identifier("api"), call));
    }
}