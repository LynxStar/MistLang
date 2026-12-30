using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterDomainTests
{
    private static string? Domain(string parameters, int ordinal)
    {
        var f = new TypeResolutionFragments();
        _ = f.RegisterArray();
        foreach(var name in new[] { "Char", "Single", "Decimal" })
        {
            f.Binding.Register(f.Binding.Built.Type(name));
        }

        var alias = new TypeAlias("Small", "Probe", f.Binding.Types, null,
            ParsedSyntax.Parse("public type Small = int >= 0;", MistParser.WithPositions.ParseTypeAliasDeclaration))
        {
            AliasedType = HandBuiltModel.Refined(f.Binding.Built.Type("Int32")),
        };
        f.Binding.Register(alias);
        var type = Populate(f, parameters);

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        return type.TypeParametersList[ordinal].Domain?.FullyQualifiedName;
    }

    private static ClassType Populate(TypeResolutionFragments f, string parameters)
    {
        var type = new ClassType("Subject", "Probe", f.Binding.Types, null, null);
        var syntax = ParsedSyntax.Parse(parameters, MistParser.WithPositions.ParseTypeParameterList);
        var domains = new TypeParameterDomainResolver(f.Binding.Builder, f.Resolver);
        TypeParameterPopulator.Populate(type, type.Scope, type, syntax, f.Binding.Diagnostics, domains);
        return type;
    }

    [Fact]
    public void OrdinaryParameter_RangesOverType()
    {
        Assert.Equal("Standard.Type", Domain("<T>", ordinal: 0));
    }

    [Theory]
    [InlineData("int", "Standard.Int32")]
    [InlineData("long", "Standard.Int64")]
    [InlineData("byte", "Standard.Byte")]
    [InlineData("bool", "Standard.Boolean")]
    [InlineData("char", "Standard.Char")]
    public void DependentParameter_RangesOverItsAnnotatedValueType(string keyword, string expected)
    {
        Assert.Equal(
            expected,
            Domain($"<Size:{keyword}>", ordinal: 0));
    }

    [Fact]
    public void MixedList_ResolvesEachSlotSeparately()
    {
        const string declaration = "<T, Rows:int>";

        Assert.Equal("Standard.Type", Domain(declaration, ordinal: 0));
        Assert.Equal("Standard.Int32", Domain(declaration, ordinal: 1));
    }

    [Fact]
    public void PackParameter_RangesOverAnArrayOfType()
    {
        // `params TArgs` is the dependent parameter `Type[]:TArgs`, so its domain is the array, not Type
        // and not a kind of its own.
        Assert.Equal(
            "Standard.Array<Type, unknown>",
            Domain("<params TArgs, TResult>", ordinal: 0));
    }

    [Fact]
    public void RefinementAlias_IsAdmittedByWhatItRefines()
    {
        // The spelling the standard library actually uses: Array's length is declared against the
        // alias, so rejecting it would refuse Standard itself.
        Assert.Equal(
            "Probe.Small",
            Domain("<N:Small>", ordinal: 0));
    }

    [Theory]
    [InlineData("string")]
    [InlineData("float")]
    [InlineData("double")]
    [InlineData("decimal")]
    public void DomainThatCannotCarryIdentity_IsRefused(string keyword)
    {
        var f = new TypeResolutionFragments();
        foreach(var name in new[] { "Single", "Decimal" })
        {
            f.Binding.Register(f.Binding.Built.Type(name));
        }

        _ = Populate(f, $"<V:{keyword}>");

        var error = Assert.Single(f.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0407" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(keyword, error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FixedSizePack_PinsTheArityInItsDomain()
    {
        Assert.Equal(
            "Standard.Array<Type, 3>",
            Domain("<Type[3]:TArgs>", ordinal: 0));
    }
}