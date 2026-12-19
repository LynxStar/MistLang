using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal static class PatternCalls
{
    public static Property? GetterOf(PropertySubpattern subpattern)
    {
        return subpattern is { IsMemberFailed: false, Member: PropertyResult result } && TestsOrBinds(subpattern.Pattern)
            ? result.Property
            : null;
    }

    public static IEnumerable<object> Of(ListPattern list)
    {
        if(CountOf(list) is { } count)
        {
            yield return count;
        }

        if((list.Indexer ?? list.Reads?.Indexer) is { } indexer
            && list.Elements.Any(element => !element.IsSlice && TestsOrBinds(element.Subpattern)))
        {
            yield return indexer;
        }

        if(((object?)list.Slice?.Indexer ?? list.Slice?.Method) is { } slice
            && list.Elements.Any(element => element.IsSlice && TestsOrBinds(element.Subpattern)))
        {
            yield return slice;
        }
    }

    public static Property? CountOf(ListPattern list)
    {
        return list.Elements is [{ IsSlice: true, Subpattern: null }] ? null : list.Reads?.Count ?? list.Count ?? list.Slice?.Count;
    }

    public static bool TestsOrBinds(Pattern? pattern)
    {
        return pattern switch
        {
            null or CatchAllPattern { Binding: null } => false,
            TuplePattern { TestedType: null, OpenPack: null, Binding: null, MovesScrutinee: false } tuple => tuple.Elements.Any(TestsOrBinds),
            ConjunctionPattern conjunction => conjunction.Operands.Any(TestsOrBinds),
            _ => true,
        };
    }
}