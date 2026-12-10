using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ResultProjectionTargetTests
{
    private readonly ClassType successPayload = new("Void", "Standard", null, null, null);
    private readonly UnionType errorPayload;

    public ResultProjectionTargetTests()
    {
        errorPayload = new UnionType([new ClassType("String", "Standard", null, null, null), successPayload]);
    }

    [Theory]
    [InlineData("AsSuccess", true, true)]
    [InlineData("AsFailure", true, false)]
    [InlineData("AsSuccess", false, true)]
    [InlineData("AsFailure", false, false)]
    public void ExplicitProjectionTargetsItsOwnPayload(string method, bool parenthesized, bool success)
    {
        var node = new PostfixNode
        {
            Target = parenthesized ? Parenthesized() : VoidLiteral(),
            Suffix = [Call(method)],
        };

        var actual = ResultPropagationBinder.ProjectionTarget(node, Context(ExpectedResult()));

        Assert.Same(success ? successPayload : errorPayload, actual);
    }

    [Fact]
    public void OrdinaryMethodDoesNotInheritAResultPayload()
    {
        var node = new PostfixNode { Target = Parenthesized(), Suffix = [Call("Inspect")] };

        Assert.Null(ResultPropagationBinder.ProjectionTarget(node, Context(ExpectedResult())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProjectionRequiresAnExpectedResult(bool hasOrdinaryTarget)
    {
        var node = new PostfixNode { Target = Parenthesized(), Suffix = [Call("AsSuccess")] };

        Assert.Null(ResultPropagationBinder.ProjectionTarget(node, Context(hasOrdinaryTarget ? successPayload : null)));
    }

    [Theory]
    [InlineData("argument")]
    [InlineData("type argument")]
    [InlineData("following member")]
    [InlineData("member without call")]
    [InlineData("conditional call")]
    public void OtherPostfixShapesDoNotSupplyAProjectionPayload(string shape)
    {
        var node = new PostfixNode
        {
            Target = Parenthesized(),
            Suffix = shape switch
            {
                "argument" => [new MethodCallSuffixPostfixSuffixNode
                {
                    Name = BindingFragments.Token("AsSuccess"),
                    Arguments = BindingFragments.Arguments(BindingFragments.Expression(new TrueLiteralExpressionPrimaryNode())),
                }],
                "type argument" => [new MethodCallSuffixPostfixSuffixNode
                {
                    Name = BindingFragments.Token("AsSuccess"),
                    TypeArgs = BindingFragments.TypeArguments("Int32"),
                }],
                "following member" => [Call("AsSuccess"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Payload") }],
                "member without call" => [new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("AsSuccess") }],
                "conditional call" => [new OptionalMethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token("AsSuccess") }],
                _ => throw new ArgumentOutOfRangeException(nameof(shape)),
            },
        };

        Assert.Null(ResultPropagationBinder.ProjectionTarget(node, Context(ExpectedResult())));
    }

    [Fact]
    public void UnparenthesizedIdentifierDoesNotReceiveAContextualPayloadType()
    {
        var node = new PostfixNode { Target = BindingFragments.Identifier("value"), Suffix = [Call("AsFailure")] };

        Assert.Null(ResultPropagationBinder.ProjectionTarget(node, Context(ExpectedResult())));
    }

    private ConstructedType ExpectedResult()
    {
        var definition = new ClassType("Result<,>", "Standard", null, null, null);
        definition.TypeParametersList.AddRange([new TypeParameter("T", 0, definition.Scope, definition), new TypeParameter("E", 1, definition.Scope, definition)]);
        return new ConstructedType(definition, [successPayload, errorPayload]);
    }

    private static BindingContext Context(IMistType? target)
    {
        return new BindingContext(new BodyScope(new Scope(null)), returnType: null) { TargetType = target };
    }

    private static MethodCallSuffixPostfixSuffixNode Call(string name)
    {
        return new MethodCallSuffixPostfixSuffixNode { Name = BindingFragments.Token(name) };
    }

    private static TypeLiteralExpressionPrimaryNode VoidLiteral()
    {
        return new TypeLiteralExpressionPrimaryNode { TypeRef = new TypeReferenceNode { First = new VoidSingleTypeRefSingleTypeRefNode() } };
    }

    private static ParenthesizedExpressionPrimaryNode Parenthesized()
    {
        return new ParenthesizedExpressionPrimaryNode { Inner = BindingFragments.Expression(VoidLiteral()) };
    }
}