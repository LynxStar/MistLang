using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Content;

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

        foreach(var slice in new[] { false, true })
        {
            if(list.Elements.FirstOrDefault(element => element.IsSlice == slice && TestsOrBinds(element.Subpattern)) is { } demanded
                && MemberOf(list, demanded) is { } member)
            {
                yield return member;
            }
        }
    }

    public static IEnumerable<object> Counted(ListPattern list)
    {
        return list.Reads is not null ? Of(list) : list.Slice is { } slice
            ? Of(list).Where(member => member == slice.Count || member == slice.Indexer || member == slice.Method) : [];
    }

    public static Indexer? PositionOf(ListPattern list)
    {
        return list.Indexer ?? list.Reads?.Indexer;
    }

    public static object? MemberOf(ListPattern list, ListPatternElement element)
    {
        return element.IsSlice ? (object?)list.Slice?.Indexer ?? list.Slice?.Method : PositionOf(list);
    }

    public static bool NeedsLength(ListPattern list)
    {
        return list.Elements is not [{ IsSlice: true, Subpattern: null }];
    }

    public static Property? CountOf(ListPattern list)
    {
        return NeedsLength(list) ? list.Reads?.Count ?? list.Count ?? list.Slice?.Count : null;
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