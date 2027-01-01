using Mist.Common.Diagnostics;

namespace Mist.Tests.Helpers;

internal static class PurityAssertions
{
    public static void Refused(IReadOnlyList<Diagnostic> findings, string expected, string named)
    {
        var finding = Assert.Single(findings);

        Assert.Equal(expected, finding.Number.Value);
        Assert.Contains(named, finding.Message, StringComparison.Ordinal);
    }
}