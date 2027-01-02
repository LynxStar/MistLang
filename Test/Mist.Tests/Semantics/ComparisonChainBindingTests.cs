using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using Storm.Runtime;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ComparisonChainBindingTests
{
    [Theory]
    [InlineData("1 < missing < skipped")]
    [InlineData("1 == missing == skipped")]
    [InlineData("true && missing && skipped")]
    [InlineData("true || missing || skipped")]
    [InlineData("maybe ?? missing ?? skipped")]
    public void ARejectedRightOperandSurvivesTheFoldAndSkipsLaterOperands(string text)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        var optional = fragments.Built.Interner.GetOrCreateUnionType([integer, fragments.Built.Type("Void")]);
        _ = fragments.Local("maybe", optional);
        using var target = fragments.Binding.PushTargetType(fragments.Built.Type("String"), isFailed: true);
        using var operand = fragments.Binding.PushOperand(true);
        var chain = Assert.IsType<AssignmentFormExpressionNode>(ParsedSyntax.Expression(text)).Assignment.Target;
        var offset = text.IndexOf("missing", StringComparison.Ordinal);
        var rejecting = FindBitwiseAt(chain, offset);
        var origin = Assert.IsType<ParsedOrigin>(rejecting.Origin);
        rejecting.Origin = origin with
        {
            AmbiguousTypeArgumentSpans = [new SourceSpan(offset, 2), new SourceSpan(offset + 3, 4)],
        };

        var result = OperatorBinder.BindVoidCoalescing(chain, fragments.Binding, fragments.Builder, out var rejected);

        Assert.True(rejected);
        Assert.Same(rejecting, Assert.IsType<ErrorExpression>(result).Node);
        Assert.Same(fragments.Built.Type("String"), fragments.Binding.TargetType);
        Assert.True(fragments.Binding.TargetTypeIsFailed);
        Assert.True(fragments.Binding.IsOperand);
        Assert.Collection(fragments.Diagnostics.Admitted,
            report => assertRejectedSpan(report, offset, 2),
            report => assertRejectedSpan(report, offset + 3, 4));

        void assertRejectedSpan(Diagnostic report, int start, int length)
        {
            Assert.Same(ParserDiagnostics.ParseError, report.Descriptor);
            Assert.Equal(ParserDiagnostics.NameDependentArgument, report.Message);
            var range = Assert.IsType<SourceRange>(report.Location);
            Assert.Same(origin.Source, range.File.Text);
            Assert.Equal((start, length), (range.Offset, range.Length));
        }
    }

    [Theory]
    [InlineData("1", 0)]
    [InlineData("missing + 1", 1)]
    [InlineData("missing + other", 2)]
    public void AnUnrejectedTrialCommitsTheSameOccurrencesInOrder(string text, int expectedCount)
    {
        var chain = Assert.IsType<AssignmentFormExpressionNode>(ParsedSyntax.Expression(text)).Assignment.Target;
        var bitwise = FindBitwiseAt(chain, 0);
        var origin = Assert.IsType<ParsedOrigin>(bitwise.Origin);
        var direct = new BindingFragments();
        var directResult = OperatorBinder.BindVoidCoalescing(chain, direct.Binding, direct.Builder, out var directRejected);

        bitwise.Origin = origin with { AmbiguousTypeArgumentSpans = [new SourceSpan(0, 1)] };
        var speculative = new BindingFragments();
        var result = OperatorBinder.BindVoidCoalescing(chain, speculative.Binding, speculative.Builder, out var rejected);

        Assert.False(directRejected);
        Assert.False(rejected);
        Assert.IsType(directResult.GetType(), result);
        Assert.Same(directResult.Node, result.Node);
        Assert.Equal(expectedCount, speculative.Diagnostics.Admitted.Count);
        Assert.Equal(
            direct.Diagnostics.Admitted.Select(report => (report.Descriptor, report.Message, report.Location)),
            speculative.Diagnostics.Admitted.Select(report => (report.Descriptor, report.Message, report.Location)));
    }

    private static BitwiseOrNode FindBitwiseAt(SyntaxNode node, int offset)
    {
        return Assert.Single(Descendants(node).OfType<BitwiseOrNode>(), part => part.Span.Start == offset);
    }

    private static IEnumerable<SyntaxNode> Descendants(SyntaxNode node)
    {
        foreach(var child in node.Children())
        {
            if(child is not null)
            {
                yield return child;
                foreach(var descendant in Descendants(child))
                {
                    yield return descendant;
                }
            }
        }
    }
}