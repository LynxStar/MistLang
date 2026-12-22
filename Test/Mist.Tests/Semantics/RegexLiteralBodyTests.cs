using Mist.ProgramModel.Construction.Binding.Expressions;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class RegexLiteralBodyTests
{
    [Theory]
    [InlineData("a\nb", @"a\nb")]
    [InlineData("a\r\nb", @"a\r\nb")]
    [InlineData("a\u0085b", @"a\u0085b")]
    [InlineData("a\u2028b", @"a\u2028b")]
    [InlineData("a\u2029b", @"a\u2029b")]
    [InlineData("\\\n\"", @"\\\n\""")]
    [InlineData(@"a\nb", @"a\\nb")]
    public void ALineEndInARegexLiteral_IsEscapedInItsBody(string written, string body)
    {
        Assert.Equal(body, LiteralBinder.Quoted(written));
    }
}