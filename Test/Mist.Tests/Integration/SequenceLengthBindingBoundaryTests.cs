using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Integration;

[Trait("Tier", "4")]
public sealed class SequenceLengthBindingBoundaryTests
{
    [Fact]
    public void ArrayLiteralLengthReachesTheIndexRuleThroughItsBoundType()
    {
        var binder = new BindingFragments();
        binder.Register(binder.Built.Type("Array<,>"));
        static ExpressionNode number(string value)
        {
            return BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token(value) });
        }

        var syntax = BindingFragments.At<ArrayLiteralExpressionPrimaryNode>();
        syntax.Elements = new ArrayElementListNode { First = number("1"), Expressions = [number("2"), number("3")] };
        var literal = Assert.IsType<ArrayLiteralExpression>(binder.Bind(syntax));
        var integer = binder.Built.Type("Int32");
        IndexExpression at(long offset)
        {
            return new(HandBuiltModel.Node(), literal, HandBuiltModel.Literal(integer, offset), integer) { ParameterType = integer };
        }

        var body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(at(2L)), HandBuiltRefinements.Evaluate(at(3L)));

        Assert.Empty(binder.Diagnostics.Admitted);
        var finding = Assert.Single(binder.Built.Analyze(new RefinementAnalyzer(), body));
        Assert.Equal("MIST0274", finding.Number.Value);
        Assert.Contains("Index 3", finding.Message, StringComparison.Ordinal);
    }
}