using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
    [InlineData("Owner", true, 1)]
    [InlineData("Borrowed", false, 0)]
    [InlineData("Owner", null, 1)]
    [InlineData("Borrowed", null, 0)]
    public void AWithOverANameTheCheckHoldsAsALeaseCountsNoDropAtItsExit(string inferred, bool? owns, int drops)
    {
        var original = f.Local("original", ownership: OwnershipKind.Owned);
        var alias = f.Local("alias");
        var scope = With(Ref(alias), HandBuiltModel.Block());
        var body = HandBuiltModel.Block(Declare(original, f.New(1)), HandBuiltModel.Block(Declare(alias, Ref(original)), scope));
        var tiers = new LocalTiers(asked => ReferenceEquals(asked, alias) ? Enum.Parse<Holder>(inferred) : null, asked => ReferenceEquals(asked, scope) ? owns : null);
        var program = new AnalysisScope([], [new SourceRoot(body, null, MistAssembly.Synthetic, null)], [], []);

        Assert.Equal(drops, new ContextCalls(new FlowGraphs(), program, f.Model.Interner, tiers).Sites.Count(site => ReferenceEquals(site.About, scope.Value)));
    }
}