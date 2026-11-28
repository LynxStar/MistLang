using Mist.ProgramAnalysis.Rules;

namespace Mist.ProgramAnalysis;

internal static class Anchors
{
    /// <summary>
    /// A path that repeats a field names a value through a cycle of the type's shape, so it is cut at the repetition: what
    /// the shorter path holds is what any longer one reaches.
    /// </summary>
    public static Place Cut(Place place)
    {
        for(var i = 1; i < place.Path.Length; i++)
        {
            for(var j = 0; j < i; j++)
            {
                if(ReferenceEquals(place.Path[i], place.Path[j]))
                {
                    return place.AncestorsAndSelf().First(ancestor => ancestor.Path.Length == i);
                }
            }
        }

        return place;
    }
}