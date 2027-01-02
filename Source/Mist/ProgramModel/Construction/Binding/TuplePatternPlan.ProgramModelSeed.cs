using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal interface ITuplePatternSteps
{
    bool BindElement(int index, IMistType type);
    bool MayMatch(int index, IMistType type);
    IMistType Unrefined(IMistType type);
    IMistType Union(IReadOnlyList<IMistType> types);
}

internal sealed class TuplePatternPlan
{
    public IMistType NarrowedType { get; }
    public IMistType? Constituent { get; }

    private TuplePatternPlan(IMistType narrowed, IMistType? selected)
    {
        NarrowedType = narrowed;
        Constituent = selected;
    }

    public static TuplePatternPlan? Correlate(IUnionType input, int width, IMistType error, ITuplePatternSteps steps)
    {
        var candidates = new List<ITupleType>();
        foreach(var part in input.Constituents)
        {
            if(part is ITupleType tuple && tuple.ElementTypes.Count == width)
            {
                candidates.Add(tuple);
            }
        }

        for(var i = 0; i < width; i++)
        {
            if(!steps.BindElement(i, Flow(candidates, i, error, steps)))
            {
                return null;
            }

            var kept = 0;
            for(var j = 0; j < candidates.Count; j++)
            {
                var candidate = candidates[j];
                if(steps.MayMatch(i, candidate.ElementTypes[i]))
                {
                    candidates[kept] = candidate;
                    kept++;
                }
            }

            candidates.RemoveRange(kept, candidates.Count - kept);
        }

        if(candidates.Count == 1)
        {
            return new TuplePatternPlan(candidates[0], candidates[0]);
        }

        return new TuplePatternPlan(input, null);
    }

    private static IMistType Flow(List<ITupleType> candidates, int index, IMistType error, ITuplePatternSteps steps)
    {
        if(candidates.Count == 0)
        {
            return error;
        }

        var first = candidates[0].ElementTypes[index];
        if(candidates.Count == 1)
        {
            return first;
        }

        var common = steps.Unrefined(first);
        var shared = true;
        var types = new List<IMistType>(candidates.Count);
        types.Add(first);
        for(var i = 1; i < candidates.Count; i++)
        {
            var item = candidates[i].ElementTypes[index];
            types.Add(item);
            if(!EqualityComparer<IMistType>.Default.Equals(common, steps.Unrefined(item)))
            {
                shared = false;
            }
        }

        if(shared)
        {
            return common;
        }

        return steps.Union(types);
    }

    public static IReadOnlyList<IMistType>? OpenPack(int width, Func<int, IMistType> elementAt, ITuplePatternSteps steps)
    {
        var types = new List<IMistType>(width);
        for(var i = 0; i < width; i++)
        {
            var item = elementAt(i);
            types.Add(item);
            if(!steps.BindElement(i, item))
            {
                return null;
            }
        }

        return types;
    }
}