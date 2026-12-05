using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionLifetimeEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AUnionLocalIsReleasedThroughItsCarrierAndAnOptionalOnlyWhenPresent()
    {
        var u = f.Local("u", f.TokenOrText);
        var m = f.Local("m", f.Optional(f.Token));

        Assert.Equal(
            """
            Union_String_Token u = new Token(1);
            try
            {
                Token? m = new Token(2);
                try
                {
                }
                finally
                {
                    m?.Drop();
                }
            }
            finally
            {
                u.Drop();
            }
            """.ReplaceLineEndings("\n"),
            Emitted(HandBuiltModel.Block(Declare(u, f.New(1)), Declare(m, f.New(2)))));
    }
}