using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class AsyncModifierPlacementTests
{
    [Theory]
    [InlineData("operator")]
    [InlineData("implicit-cast-operator")]
    [InlineData("explicit-cast-operator")]
    [InlineData("constructor")]
    [InlineData("field")]
    [InlineData("block-property")]
    [InlineData("expression-bodied-property")]
    [InlineData("indexer")]
    public void AsyncOnADeclarationThatIsNotAMethodIsRefused(string declaration)
    {
        var f = new BindingFragments();

        var member = declaration switch
        {
            "operator" => "static async Int32 operator +(Int32 left, Int32 right) {}",
            "implicit-cast-operator" => "static async implicit operator Int32(Int32 value) {}",
            "explicit-cast-operator" => "static async explicit operator Int32(Int32 value) {}",
            "constructor" => "async Host() {}",
            "field" => "async Int32 count;",
            "block-property" => "async Int32 Count { get; }",
            "expression-bodied-property" => "async Int32 Count => count;",
            "indexer" => "async Int32 this[Int32 slot] { get {} }",
            _ => throw new ArgumentException("Unknown declaration", nameof(declaration)),
        };
        _ = Declare(f, member);

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0323", diagnostic.Number.Value);
        Assert.Equal(14, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AsyncOnAMethodIsAdmitted()
    {
        var f = new BindingFragments();

        var host = Declare(f, "async Int32 Compute() {}");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(Assert.Single(host.MethodsList).Modifiers.IsAsync);
    }

    private static ClassType Declare(BindingFragments f, string member)
    {
        var declaration = ParsedSyntax.Parse($"class Host {{ {member} }}", MistParser.WithPositions.ParseTypeDeclaration);
        var host = new ClassType("Host", "Probe", f.Types, null, declaration);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(host);
        return host;
    }
}