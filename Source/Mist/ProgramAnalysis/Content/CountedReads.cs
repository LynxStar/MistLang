using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

/// <summary>
/// Accessibility checks the named shape even when a discard skips evaluation.
/// </summary>
internal static class CountedReads
{
    public static IReadOnlyList<object> Declared(CountedIndexer? reads, CountedSlice? slice)
    {
        var members = new List<object>();

        foreach(var member in new object?[] { reads?.Count, reads?.Indexer, slice?.Count, slice?.Indexer, slice?.Method })
        {
            if(member is not null && !members.Contains(member, ReferenceEqualityComparer.Instance))
            {
                members.Add(member);
            }
        }

        return members;
    }
}