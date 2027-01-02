using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Types;

internal static class UnionCanonicalization
{
    public static List<IMistType> Normalize(IReadOnlyList<IMistType> constituents, Func<IMistType, IMistType, bool> sameButNames)
    {
        var distinct = new List<IMistType>(constituents.Count);
        Gather(constituents, distinct, sameButNames);
        Sort(distinct);
        return distinct;
    }

    public static IMistType? Bare(IReadOnlyList<IMistType> normalized)
    {
        return normalized.Count == 1 ? normalized[0] : null;
    }

    private static void Gather(
        IReadOnlyList<IMistType> constituents, List<IMistType> distinct, Func<IMistType, IMistType, bool> sameButNames)
    {
        for(var i = 0; i < constituents.Count; i++)
        {
            var constituent = constituents[i];
            if(constituent is IUnionType nested)
            {
                Gather(nested.Constituents, distinct, sameButNames);
            }
            else
            {
                Admit(constituent, distinct, sameButNames);
            }
        }
    }

    private static void Admit(IMistType constituent, List<IMistType> distinct, Func<IMistType, IMistType, bool> sameButNames)
    {
        for(var i = 0; i < distinct.Count; i++)
        {
            if(sameButNames(distinct[i], constituent))
            {
                if(distinct[i] is INamedTupleType named && !SameNames(named, constituent))
                {
                    distinct[i] = named.Underlying;
                }

                return;
            }
        }

        distinct.Add(constituent);
    }

    private static bool SameNames(INamedTupleType named, IMistType constituent)
    {
        return constituent is INamedTupleType other && named.ElementNames.SequenceEqual(other.ElementNames, StringComparer.Ordinal);
    }

    // List.Sort is unstable, and types with one qualified name must keep the order they were written in.
    private static void Sort(List<IMistType> distinct)
    {
        for(var i = 1; i < distinct.Count; i++)
        {
            var moved = distinct[i];
            var name = moved.FullyQualifiedName;
            var slot = i;
            while(slot > 0 && StringComparer.Ordinal.Compare(distinct[slot - 1].FullyQualifiedName, name) > 0)
            {
                distinct[slot] = distinct[slot - 1];
                slot--;
            }

            distinct[slot] = moved;
        }
    }
}