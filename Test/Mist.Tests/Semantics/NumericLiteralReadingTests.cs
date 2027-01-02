using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class NumericLiteralReadingTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void OnlyAnAbsentReadingReportsOutOfRange(object? value)
    {
        var node = HandBuiltModel.Node();
        var site = new Site();

        Assert.Same(site.Answer, NumericLiteralReading.Bind(node, "original_lexeme", value, site));
        Assert.Same(node, site.Node);
        Assert.Same(value, site.Value);
        Assert.Equal(value is null ? "original_lexeme" : null, site.Lexeme);
        Assert.Equal(value is null ? "failure" : "constant", Assert.Single(site.Calls));
    }

    private sealed class Site : INumericLiteralSite
    {
        public IFailureValue Answer { get; } = new ErrorExpression(HandBuiltModel.Node());
        public SyntaxNode? Node { get; private set; }
        public object? Value { get; private set; }
        public string? Lexeme { get; private set; }
        public List<string> Calls { get; } = [];

        public IFailureValue Constant(SyntaxNode node, object value)
        {
            Calls.Add("constant");
            Node = node;
            Value = value;
            return Answer;
        }

        public IFailureValue OutOfRange(SyntaxNode node, string lexeme)
        {
            Calls.Add("failure");
            Node = node;
            Lexeme = lexeme;
            return Answer;
        }
    }
}