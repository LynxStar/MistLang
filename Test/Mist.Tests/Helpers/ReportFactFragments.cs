using System.Collections.Immutable;
using Mist.ProgramAnalysis.Ownership;

namespace Mist.Tests.Helpers;

internal static class ReportFactFragments
{
    public static object? Subject(ImmutableArray<Call> calls)
    {
        return Assert.Single(calls.SelectMany(call => call.Refused)).Subject;
    }
}