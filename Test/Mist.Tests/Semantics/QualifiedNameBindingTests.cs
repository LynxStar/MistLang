using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class QualifiedNameBindingTests
{
    [Fact]
    public void AQualifiedNameThatResolvesToNothingIsRefusedAtItsSegment()
    {
        var f = Fragments();

        var bound = f.Bind("System.NoSuchType");

        _ = Assert.IsType<ErrorExpression>(bound);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0296", diagnostic.Number.Value);
        Assert.Equal("The name 'System.NoSuchType' could not be found in this scope.", diagnostic.Message);
        Assert.Equal(8, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void ACallThroughAnUnresolvedQualificationIsRefusedOnce()
    {
        var f = Fragments();
        _ = f.Bind("System.NoSuchType.Parse()");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0296", diagnostic.Number.Value);
        Assert.Equal(8, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AnIntrinsicClrNameInExpressionPositionIsTheStandardType()
    {
        var f = Fragments();

        var bound = f.Bind("System.Int32");

        Assert.Same(f.Built.Type("Int32"), Assert.IsType<TypeLiteralExpression>(bound).ReferencedType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AMemberTheIntrinsicLacksIsRefusedNamingTheStandardType()
    {
        var f = Fragments();

        _ = f.Bind("System.Int32.MaxValue");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0301", diagnostic.Number.Value);
        Assert.Equal("'int' has no member named 'MaxValue'.", diagnostic.Message);
    }

    [Fact]
    public void AnIntrinsicClrNameInTypePositionIsTheStandardType()
    {
        var f = Fragments();
        var reference = ParsedSyntax.Parse("System.Int32", MistParser.WithPositions.ParseTypeReference);

        var resolved = f.Builder.Resolver.Resolve(reference, f.Scope);

        Assert.Same(f.Built.Type("Int32"), resolved);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static BindingFragments Fragments()
    {
        var f = new BindingFragments();
        _ = f.Built.Model.GetOrAddNamespace("System");
        f.Built.Model.RegisterClrName("System.Int32", f.Built.Type("Int32"));
        return f;
    }
}