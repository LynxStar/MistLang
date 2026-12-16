using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal static class NewtypeSourceCycles
{
    public static IReadOnlyList<Newtype> Find(IEnumerable<Newtype> newtypes)
    {
        var checkedTypes = new HashSet<Newtype>();
        var cycles = new List<Newtype>();

        foreach(var start in newtypes)
        {
            var path = new List<Newtype>();
            var indices = new Dictionary<Newtype, int>();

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

    private static Newtype? Source(Newtype newtype)
    {
        return ((newtype.SourceType as ConstructedType)?.Definition ?? newtype.SourceType) as Newtype;
    }
}