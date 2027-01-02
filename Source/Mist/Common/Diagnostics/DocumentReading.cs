namespace Mist.Common.Diagnostics;

internal sealed class DocumentReading(DiagnosticDocument document) : IDocumentContent
{
    public string? Compiler => document.Compiler;

    public string? Command => document.Command;

    public string? Project => document.Project;

    public string? Outcome => document.Outcome;

    public int Minimum => (int)document.Minimum;

    // Counted through the interface because a default array is refused there with InvalidOperationException.
    public int DiagnosticCount => ((IReadOnlyCollection<Diagnostic>)document.Diagnostics).Count;

    public int NativeCount => document.Native.Length;

    public int Severity(int index)
    {
        return (int)document.Diagnostics[index].Severity;
    }

    public IOccurrenceContent Diagnostic(int index)
    {
        return new OccurrenceReading(document.Diagnostics[index]);
    }

    public INativeContent Native(int index)
    {
        return new NativeReading(document.Native[index]);
    }
}

internal sealed class NativeReading(NativeDiagnostic native) : INativeContent
{
    public string? Provider => native.Provider;

    public string? Code => native.Code;

    public string? Severity => native.Severity;

    public string? Message => native.Message;

    public IPlace Location => new PlaceContent(native.Location);
}