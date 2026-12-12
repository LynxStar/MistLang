using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal static class PatternCalls
{
    public static Property? GetterOf(PropertySubpattern subpattern)
    {
        return subpattern is { IsMemberFailed: false, Member: PropertyResult result } && ReadsValue(subpattern.Pattern)
            ? result.Property
            : null;
    }

    public static IEnumerable<object> Of(ListPattern list)
    {
        if(list.Elements is not [{ IsSlice: true, Subpattern: null }]
            && (list.Count ?? list.Reads?.Count ?? list.Slice?.Count) is { } count)
        {
            yield return count;
        }

        if((list.Indexer ?? list.Reads?.Indexer) is { } indexer
            && list.Elements.Any(element => !element.IsSlice && ReadsValue(element.Subpattern)))
        {
            yield return indexer;
        }

        if(((object?)list.Slice?.Indexer ?? list.Slice?.Method) is { } slice
            && list.Elements.Any(element => element.IsSlice && ReadsValue(element.Subpattern)))
        {
            yield return slice;
        }
    }

    private static bool ReadsValue(Pattern? pattern)
    {
        return pattern is not (null or CatchAllPattern { Binding: null });
    }
}