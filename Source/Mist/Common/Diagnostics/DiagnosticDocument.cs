using System.Collections.Immutable;

namespace Mist.Common.Diagnostics;

// Native severity tokens belong to the provider; they do not extend the admitted Mist severity set.
public sealed record NativeDiagnostic(string Provider, string Code, string Severity, string Message, Location Location);

public sealed record DiagnosticDocument(
    string Compiler,
    string Command,
    string Project,
    string Outcome,
    ImmutableArray<Diagnostic> Diagnostics,
    ImmutableArray<NativeDiagnostic> Native,
    DiagnosticSeverity Minimum = DiagnosticSeverity.Info);

public sealed record DiagnosticCounts(int Admitted, int Errors, int Warnings, int Info, int Hidden)
{
    public static bool IsVisible(Diagnostic diagnostic, DiagnosticSeverity minimum)
    {
        return SeverityTally.IsVisible((int)diagnostic.Severity, (int)minimum);
    }

    public static DiagnosticCounts From(IEnumerable<Diagnostic> diagnostics, DiagnosticSeverity minimum)
    {
        var tally = new SeverityTally((int)minimum);
        foreach(var diagnostic in diagnostics)
        {
            tally.Add((int)diagnostic.Severity);
        }

        return new DiagnosticCounts(tally.Admitted, tally.Errors, tally.Warnings, tally.Info, tally.Hidden);
    }
}