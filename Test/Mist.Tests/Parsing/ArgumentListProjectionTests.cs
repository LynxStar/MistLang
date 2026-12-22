using Mist.Generated;
using Mist.Tests.Generators;
using Storm.Runtime;

namespace Mist.Tests.Parsing;

[Trait("Tier", "1")]
public sealed class ArgumentListProjectionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetAllExpressionsPreservesMixedArgumentIdentityAndOrder(bool firstIsRef)
    {
        var first = Identifier("first");
        var second = Identifier("second");
        var third = Identifier("third");
        var arguments = new ArgumentListNode
        {
            Argument = Wrap(first, firstIsRef),
            Arguments = [Wrap(second, !firstIsRef), Wrap(third, firstIsRef)],
        };

        Assert.Collection(arguments.GetAllExpressions(),
            expression => Assert.Same(first, expression),
            expression => Assert.Same(second, expression),
            expression => Assert.Same(third, expression));
    }

    private static ExpressionNode Identifier(string name)
    {
        return MistAstGenerator.WrapPrimary(new IdentifierExpressionPrimaryNode
        {
            Name = new Token((int)TokenKind.IDENTIFIER, new SourceSpan(0, name.Length),
                new LinePosition(1, 1), new LinePosition(1, name.Length + 1), TokenChannel.Default, name),
        });
    }

    private static ArgumentNode Wrap(ExpressionNode expression, bool isRef)
    {
        return isRef
            ? new RefArgumentArgumentNode { Expression = expression }
            : new ValueArgumentArgumentNode { Expression = expression };
    }
}