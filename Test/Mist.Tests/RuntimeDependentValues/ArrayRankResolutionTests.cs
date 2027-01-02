using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

public sealed class ArrayRankResolutionTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("int[n]", true)]
    [InlineData("Thing[n]", true)]
    [InlineData("Outer<int>.Inner[n]", true)]
    [InlineData("(int)[n]", true)]
    [InlineData("func<int>[n]", true)]
    [InlineData("func[n]", true)]
    [InlineData("func[n]?", false)]
    [InlineData("int[n] | string", false)]
    [InlineData("int[3]", false)]
    [InlineData("int[]", false)]
    [InlineData("(int[n])", false)]
    public void OnlyTheOuterNamedRankCanReadReturnParameters(string text, bool eligible)
    {
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
        var rank = ArrayRankResolution.ReturnRank(node, false);

        Assert.Equal(eligible, rank is not null);
        if(eligible)
        {
            Assert.Same(Assert.Single(node.First.Children().OfType<ArrayRankSuffixNode>()), rank);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("n", true)]
    [InlineData("N", false)]
    [InlineData("n.Length", false)]
    public void MatchingIsSimpleOrdinalAndKeepsTheFirstDeclaration(string text, bool matches)
    {
        var name = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseQualifiedIdentifier);
        var first = new Parameter("n", ErrorType.Instance);
        var second = new Parameter("n", ErrorType.Instance);

        Assert.Same(matches ? first : null, ArrayRankResolution.Find(name, [first, second]));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheUnspecifiedLengthUsesTheInternedIntegerDomainBeforeSlotsSettle()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var node = ParsedSyntax.Parse("int[]", MistParser.WithPositions.ParseTypeReference);
        var resolver = f.Builder.Resolver;

        var array = Assert.IsType<ConstructedType>(resolver.Resolve(node, f.Scope));

        Assert.Same(f.Built.Type("Int32"), Assert.IsType<UnknownValueType>(array.TypeArguments[1]).Domain);
        Assert.Same(array, resolver.ConstructArray(f.Built.Type("Int32"), null));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("int[]", "MIST0298", 0, 5)]
    [InlineData("int[n]", "MIST0298", 3, 3)]
    [InlineData("int[2147483648]", "MIST0377", 3, 12)]
    [InlineData("Int32...", "MIST0645", 0, 8)]
    [InlineData("Missing...", "MIST0298", 0, 10)]
    public void ResolutionFailsOnceAtTheResponsibleSyntax(string text, string number, int offset, int length)
    {
        var f = new BindingFragments();
        var node = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);

        var result = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(result.IsFailed);
        Assert.Same(ErrorType.Instance, result.Type);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(number, diagnostic.Number.Value);
        var location = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal((offset, length), (location.Offset, location.Length));
    }
}