using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class RealAndTextLiteralBindingTests
{
    [Fact]
    public void ConsumersSelectOnlyTheConfiguredLiteralHelpers()
    {
        var target = typeof(RealAndTextLiteralBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var core = typeof(LiteralBinder).Assembly;

        Assert.All([typeof(RealLiteralValues), typeof(NumericLiteralReading), typeof(TextLiteralReading)], helper =>
        {
            Assert.Equal(target, helper.Assembly.GetName().Name);
            if(helper.Assembly != core)
            {
                Assert.Null(core.GetType(helper.FullName!));
            }
        });
    }

    [Theory]
    [InlineData("1_000000000000000000000000000000000000000.0f", "Standard.Single", "float")]
    [InlineData("79228162514264337593543950336.0M", "Standard.Decimal", "decimal")]
    [InlineData("18446744073709551616", "Standard.UInt64", "ulong")]
    public void NumericFailureRetainsItsNodeOriginalSpellingAndTypePayload(string lexeme, string identity, string spelling)
    {
        var fragments = new BindingFragments();
        var node = ParsedSyntax.Primary(lexeme);
        var bound = identity == "Standard.UInt64"
            ? LiteralBinder.BindIntegerLiteral(node, lexeme, fragments.Builder)
            : LiteralBinder.BindFloatLiteral(node, lexeme, fragments.Builder);
        var error = Assert.IsType<ErrorExpression>(bound);
        var diagnostic = Assert.Single(fragments.Diagnostics.ToImmutableArray());

        Assert.Same(node, error.Node);
        Assert.Equal("MIST0377", diagnostic.Number.Value);
        Assert.Equal(new TextValue(lexeme), diagnostic.Arguments[0]);
        Assert.Equal(new TypeValue(identity, spelling), diagnostic.Arguments[1]);
        var location = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(node.Span.Start, location.Offset);
        Assert.Equal(node.Span.Length, location.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Standard")]
    [InlineData("Other")]
    public void AQuotedBodyKeepsItsSpellingAndTheExactRegexTarget(string? space)
    {
        var fragments = new BindingFragments();
        var target = space is null ? null : new ClassType("Regex", space, null, null, null);
        var node = ParsedSyntax.Primary("\"a\\n\\\"b\"");
        var bound = LiteralBinder.BindStringLiteral(node, "\"a\\n\\\"b\"", fragments.Builder, target);

        Assert.Same(node, bound.Node);
        if(space == "Standard")
        {
            Assert.Same(target, bound.Type);
            Assert.Equal("a\\n\\\"b", Assert.IsType<RegexLiteralExpression>(bound).Pattern);
        }
        else
        {
            Assert.Equal("Standard.String", bound.Type.FullyQualifiedName);
            Assert.Equal("a\\n\\\"b", Assert.IsType<LiteralExpression>(bound).Value);
        }

        Assert.Empty(fragments.Errors());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyABoundStringLiteralTakesTheShortcut(bool literal)
    {
        var fragments = new BindingFragments();
        var target = fragments.Built.Type("Regex");
        var text = fragments.Built.Type("String");
        var node = HandBuiltModel.Node();
        var bound = literal ? new LiteralExpression(node, @"\d+", text) : fragments.Local("text", text);
        var regex = LiteralBinder.AsRegexLiteral(bound, target);

        if(literal)
        {
            Assert.NotNull(regex);
            Assert.Same(node, regex.Node);
            Assert.Same(target, regex.Type);
            Assert.Equal(@"\d+", regex.Pattern);
        }
        else
        {
            Assert.Null(regex);
        }
    }

    [Theory]
    [InlineData("1.25f", 1.25f)]
    [InlineData("1000000000000000000000000000000000000000F", null)]
    public void PatternConstantsUseTheSameRealReadingAndFailure(string lexeme, object? expected)
    {
        var fragments = new BindingFragments();
        var single = fragments.Built.Type("Single");
        fragments.Register(single);
        var node = ParsedSyntax.Parse(lexeme, Generated.MistParser.WithPositions.ParseAndPattern);
        var pattern = Assert.IsType<ComparisonPattern>(PatternBinder.BindPredicate(node, single, fragments.Binding, fragments.Builder));

        if(expected is null)
        {
            _ = Assert.IsType<ErrorExpression>(pattern.Bound);
            Assert.Equal("MIST0377", Assert.Single(fragments.Diagnostics.ToImmutableArray()).Number.Value);
        }
        else
        {
            var literal = Assert.IsType<LiteralExpression>(pattern.Bound);
            Assert.Equal(expected, literal.Value);
            Assert.Same(single, literal.Type);
            Assert.Empty(fragments.Errors());
        }
    }

    [Fact]
    public void AnExplicitRegexRemovesDelimitersBeforeQuotingItsRawBody()
    {
        var fragments = new BindingFragments();
        var type = fragments.Built.Type("Regex");
        fragments.Register(type);
        var node = ParsedSyntax.Parse("`\\d+\"\r\n\u0085\u2028\u2029`", Generated.MistParser.WithPositions.ParsePrimary);
        var bound = Assert.IsType<RegexLiteralExpression>(fragments.Bind(node));

        Assert.Same(node, bound.Node);
        Assert.Same(type, bound.Type);
        Assert.Equal("\\\\d+\\\"\\r\\n\\u0085\\u2028\\u2029", bound.Pattern);
        Assert.Empty(fragments.Errors());
    }
}