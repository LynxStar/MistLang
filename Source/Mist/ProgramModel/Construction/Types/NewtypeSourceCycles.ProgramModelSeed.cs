using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Types;

internal static class NewtypeSourceCycles
{
    public static IReadOnlyList<INewtype> Find(IEnumerable<INewtype> newtypes)
    {
        var checkedTypes = new HashSet<INewtype>();
        var cycles = new List<INewtype>();

        foreach(var start in newtypes)
        {
            var path = new List<INewtype>();
            var indices = new Dictionary<INewtype, int>();

            for(var current = start; current is not null; current = Source(current))
            {
                if(indices.TryGetValue(current, out var index))
                {
                    cycles.AddRange(path.Skip(index));
                    break;
                }

                if(!checkedTypes.Add(current))
                {
                    break;
                }

                indices.Add(current, path.Count);
                path.Add(current);
            }
        }

        return cycles;
    }

    private static INewtype? Source(INewtype newtype)
    {
        return ((newtype.SourceType as IConstructedType)?.Definition ?? newtype.SourceType) as INewtype;
    }
}