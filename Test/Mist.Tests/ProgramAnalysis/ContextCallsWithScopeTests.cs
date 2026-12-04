using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ContextCallsWithScopeTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AWithOverANameTheCheckHoldsAsALeaseCountsNoDropAtItsExit(bool owns, int drops)
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = f.Local("alias");
        var scope = With(Ref(alias), HandBuiltModel.Block());
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), HandBuiltModel.Block(Declare(alias, Ref(original)), scope));
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, alias) ? owns ? Holder.Owner : Holder.Borrowed : null, asked => ReferenceEquals(asked, scope) ? owns : null);
        var program = new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []);

        Assert.Equal(drops, new ContextCalls(program, f.Model.Interner, tiers).Sites.Count(site => ReferenceEquals(site.About, scope.Value)));
    }
}