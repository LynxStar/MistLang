namespace Mist.ProgramModel.Construction.Binding;

public interface IOverloadRetentionSite
{
    int Count { get; }
    bool Failed(int index);
    bool NeedsAnalysis(int index);
    void Report();
    void WithholdSingleAndDiscard();
}

public static class OverloadRetention
{
    public static bool Retain(bool failedEarlier, IOverloadRetentionSite site)
    {
        if(failedEarlier)
        {
            return false;
        }

        for(var i = 0; i < site.Count; i++)
        {
            if(site.Failed(i))
            {
                return false;
            }
        }

        for(var i = 0; i < site.Count; i++)
        {
            if(site.NeedsAnalysis(i))
            {
                site.WithholdSingleAndDiscard();
                return true;
            }
        }

        site.Report();
        return false;
    }
}