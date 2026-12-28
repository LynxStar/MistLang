using Mist.Common.Diagnostics;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

public sealed class UnsupportedConstructException : NotSupportedException
{
    private readonly Admission? refusal;

    internal UnsupportedConstructException(Admission refusal) : base(refusal.Occurrence.Message)
    {
        this.refusal = refusal;
    }

    public UnsupportedConstructException()
    {
    }

    public UnsupportedConstructException(string message) : base(message)
    {
    }

    public UnsupportedConstructException(string message, Exception innerException) : base(message, innerException)
    {
    }

    internal void Report(DiagnosticBag diagnostics)
    {
        if(refusal is { } admission)
        {
            diagnostics.Admit(admission);
            return;
        }

        diagnostics.ReportTyped(BackendDiagnostics.UnsupportedStagedConstruct, new Absent(AbsenceReason.Unavailable), new TextValue(Message));
    }
}