namespace Mist.ProgramModel.Construction.Binding;

public interface IOverloadReportSite
{
    int ArgumentCount { get; }
    bool ArgumentFailed(int index);
    IOverloadDescriptionFamily Candidates { get; }
    IOverloadDescriptionFamily TypeArgumentMismatch { get; }
    IOverloadDescriptionFamily Uninferred { get; }
    IOverloadDescriptionFamily Unresolvable { get; }
    IOverloadDescriptionFamily Ambiguous { get; }
    bool NoArityMatch { get; }
    bool HasEnumRefusal { get; }
    bool HasConflict { get; }
    void Arity();
    void TypeArgumentCount();
    void RefusedEnum();
    void Conflict();
    void NotInferred();
    void CannotResolve();
    void Tied();
}

public static class OverloadReporting
{
    public static void Report(IOverloadReportSite site)
    {
        for(var i = 0; i < site.ArgumentCount; i++)
        {
            if(site.ArgumentFailed(i))
            {
                return;
            }
        }

        if(AllFailed(site.Candidates))
        {
            return;
        }

        if(site.NoArityMatch)
        {
            site.Arity();
        }
        else if(site.TypeArgumentMismatch.Count > 0)
        {
            site.TypeArgumentCount();
        }
        else if(site.HasEnumRefusal)
        {
            site.RefusedEnum();
        }
        else if(site.HasConflict)
        {
            site.Conflict();
        }
        else if(site.Uninferred.Count > 0)
        {
            site.NotInferred();
        }
        else if(site.Unresolvable.Count > 0)
        {
            site.CannotResolve();
        }
        else
        {
            site.Tied();
        }
    }

    private static bool AllFailed(IOverloadDescriptionFamily candidates)
    {
        if(candidates.Count == 0)
        {
            return false;
        }

        for(var i = 0; i < candidates.Count; i++)
        {
            if(!candidates.HasFailedParameter(i))
            {
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<int> Counts(IOverloadDescriptionFamily candidates, bool typeArguments)
    {
        var counts = new List<int>();
        for(var i = 0; i < candidates.Count; i++)
        {
            var count = typeArguments ? candidates.TypeParameters(i).Count : candidates.Parameters(i).Count;
            if(!counts.Contains(count))
            {
                counts.Add(count);
            }
        }

        counts.Sort();
        return counts;
    }
}