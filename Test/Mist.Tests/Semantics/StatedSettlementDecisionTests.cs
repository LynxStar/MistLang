using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class StatedSettlementDecisionTests
{
    private static readonly Method Winner = new("Pick", HandBuiltModel.Class("Result"), [], DeclarationFragments.Public);

    /// An attempt is written as its name, with <c>~</c> for one without reports and <c>!</c> for one already decided.
    [Theory]
    [InlineData("own", "shared", false, "apply own True")]
    [InlineData("own", "shared", true, "apply own True")]
    [InlineData("own!", "shared", false, "")]
    [InlineData("", "shared", false, "apply shared True")]
    [InlineData("", "shared", true, "apply shared False")]
    [InlineData("", "shared!", false, "")]
    [InlineData("", "", false, "")]
    public void AWinnerAppliesItsOwnReadingOrElseTheSharedOne(string own, string shared, bool spreads, string expected)
    {
        Assert.Equal(expected, Settle(Winner, own, shared, spreads));
    }

    [Theory]
    [InlineData("first second", "", false, "commit first")]
    [InlineData("first second", "shared", false, "commit shared")]
    [InlineData("first second", "shared", true, "")]
    [InlineData("first second~", "shared", false, "")]
    [InlineData("first", "shared~", false, "commit shared~")]
    [InlineData("first! second", "", false, "")]
    [InlineData("first", "shared!", false, "")]
    [InlineData("", "shared", false, "commit shared")]
    [InlineData("", "", false, "")]
    public void WithNoWinnerOneReadingReportsUnlessAnotherReadTheListInSilence(string own, string shared, bool spreads, string expected)
    {
        Assert.Equal(expected, Settle(null, own, shared, spreads));
    }

    private static string Settle(Method? selected, string own, string shared, bool spreads)
    {
        var events = new List<string>();
        StatedSettlement.Settle(selected, new Attempts(own, shared, spreads, events));
        return string.Join(" ", events);
    }

    private sealed class Attempts(string own, string shared, bool spreads, List<string> events) : IStatedAttempts
    {
        private readonly IReadOnlyList<Attempt> all = [.. own.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => new Attempt(name, events))];

        public bool SharedSpreads => spreads;

        public IStatedAttempt? Shared => shared.Length == 0 ? null : new Attempt(shared, events);

        public IStatedAttempt? Of(IMethod selected)
        {
            return ReferenceEquals(Winner, selected) ? all.FirstOrDefault() : null;
        }

        public IReadOnlyList<IStatedAttempt> All()
        {
            return all;
        }
    }

    private sealed class Attempt(string name, List<string> events) : IStatedAttempt
    {
        public bool IsSilent => name.EndsWith('~');

        public bool IsDecided => name.EndsWith('!');

        public void Apply(bool report)
        {
            events.Add($"apply {name} {report}");
        }

        public void Commit()
        {
            events.Add($"commit {name}");
        }
    }
}