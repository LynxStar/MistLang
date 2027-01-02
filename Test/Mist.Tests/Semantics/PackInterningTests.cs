using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackInterningTests
{
    private readonly TypeInterner interner = new();
    private readonly IMistType domain = new TypeParameter("Domain", 0, new Scope(null), null);
    private readonly PackNotation notation;

    public PackInterningTests()
    {
        notation = new PackNotation(elements => interner.LiftPack(domain, new TypePackValue(elements)));
    }

    [Theory]
    [InlineData("U", "", "[]")]
    [InlineData(".U.", "a b c d", "a [b c] d")]
    [InlineData(".U.", "a [b c] d", "a [b c] d")]
    [InlineData(".U.", "a [b] [c] d", "a [[b] [c]] d")]
    [InlineData("BUB", "[a] b [c d]", "[a] [b] [c d]")]
    [InlineData(".U.", "a b ... [c d] e f", "a [b c d e] f")]
    [InlineData(".U.", "a ... [[b c]] d", "a [b c] d")]
    [InlineData(".U.", "a ... t d", "a [... t] d")]
    [InlineData(".U.", "a", null)]
    public void EverySpellingOfAPackIsOneInternedType(string slots, string written, string? expected)
    {
        var parameters = PackNotation.Slots(slots);
        var absorbing = slots.IndexOf('U');
        Assert.Equal(absorbing, PackBinding.AbsorbingSlot(parameters));

        var bound = PackBinding.Bind(parameters, notation.Arguments(written), absorbing, interner, domain);

        if(expected is null)
        {
            Assert.Null(bound);
            return;
        }

        Assert.NotNull(bound);
        var wanted = notation.Arguments(expected);
        Assert.Equal(wanted.Count, bound.Count);
        Assert.All(wanted.Zip(bound), pair => Assert.Same(pair.First, pair.Second));
    }

    [Fact]
    public void AnAdoptedPackKeepsItsValueInTheSlotsDomain()
    {
        var value = new TypePackValue(notation.Arguments("a"));
        var written = interner.LiftPack(new TypeParameter("other", 0, new Scope(null), null), value);

        var bound = PackBinding.Bind(PackNotation.Slots("U"), [written], 0, interner, domain);

        Assert.NotNull(bound);
        var adopted = Assert.IsType<LiftedType>(Assert.Single(bound));
        Assert.Same(domain, adopted.Type);
        Assert.Same(value, adopted.Value);
    }
}