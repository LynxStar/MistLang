namespace Mist.Common.Diagnostics;

internal sealed class ReplayFacts : IReplayFacts
{
    public static readonly ReplayFacts Instance = new();

    public int Ordinal(object occurrence)
    {
        return ((Diagnostic)occurrence).Ordinal;
    }

    public object Descriptor(object occurrence)
    {
        return ((Diagnostic)occurrence).Descriptor;
    }

    public bool IsError(object occurrence)
    {
        return ((Diagnostic)occurrence).Severity == DiagnosticSeverity.Error;
    }
}

internal sealed class ReplayScope(DiagnosticOwnership ownership, ReplayCursor cursor) : IDisposable
{
    public void Dispose()
    {
        ownership.End(cursor);
    }
}