namespace Mist.Common.Diagnostics;

internal enum SeverityRank
{
    Info,
    Warning,
    Error,
}

internal sealed class SeverityTally
{
    private readonly int minimum;

    public int Admitted { get; private set; }

    public int Errors { get; private set; }

    public int Warnings { get; private set; }

    public int Info { get; private set; }

    public int Hidden { get; private set; }

    public SeverityTally(int minimum)
    {
        this.minimum = minimum;
    }

    public static bool IsVisible(int severity, int minimum)
    {
        return severity == (int)SeverityRank.Error || severity >= minimum;
    }

    public void Add(int severity)
    {
        Admitted++;
        if(severity == (int)SeverityRank.Error)
        {
            Errors++;
        }
        else if(severity == (int)SeverityRank.Warning)
        {
            Warnings++;
        }
        else if(severity == (int)SeverityRank.Info)
        {
            Info++;
        }

        if(!IsVisible(severity, minimum))
        {
            Hidden++;
        }
    }
}