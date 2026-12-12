using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis;

internal static class ListPatternCalls
{
    public static IEnumerable<object> Of(ListPattern list)
    {
        if(list.Elements is not [{ IsSlice: true, Subpattern: null }]
            && (list.Count ?? list.Reads?.Count ?? list.Slice?.Count) is { } count)
        {
            yield return count;
        }

        if((list.Indexer ?? list.Reads?.Indexer) is { } indexer
            && list.Elements.Any(element => !element.IsSlice && ReadsValue(element)))
        {
            yield return indexer;
        }

        if(((object?)list.Slice?.Indexer ?? list.Slice?.Method) is { } slice
            && list.Elements.Any(element => element.IsSlice && ReadsValue(element)))
        {
            yield return slice;
        }
    }

    private static bool ReadsValue(ListPatternElement element)
    {
        return element.Subpattern is not (null or CatchAllPattern { Binding: null });
    }
}