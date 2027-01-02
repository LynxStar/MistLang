namespace Mist.ProgramModel.Model.Scopes;

internal sealed class NearestCandidates
{
    private readonly List<(LookupResult Result, int Depth, int Rank)> candidates = [];

    public int Count => candidates.Count;

    public void Add(LookupResult result, int depth)
    {
        candidates.Add((result, depth, RankOf(result)));
    }

    public LookupResult Decide(LookupResult? methods, int methodDepth)
    {
        var nearest = methods is null ? int.MaxValue : methodDepth;
        foreach(var candidate in candidates)
        {
            nearest = Math.Min(nearest, candidate.Depth);
        }

        var closest = new List<LookupResult>();
        if(methods is not null && methodDepth == nearest)
        {
            closest.Add(methods);
        }

        for(var rank = 0; rank < 4; rank++)
        {
            foreach(var candidate in candidates)
            {
                if(candidate.Rank == rank && candidate.Depth == nearest)
                {
                    closest.Add(candidate.Result);
                }
            }
        }

        return closest.Count switch
        {
            0 => new NotFoundResult(),
            1 => closest[0],
            _ => new AmbiguousResult(closest, nearest),
        };
    }

    private static int RankOf(LookupResult result)
    {
        return result switch
        {
            TypeResult => 0,
            FieldResult => 1,
            PropertyResult => 2,
            _ => 3,
        };
    }
}