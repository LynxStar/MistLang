using Mist.Backends.Contracts;
using Mist.Common.Diagnostics;
using Mist.Driver.Contracts;

namespace Mist.Backends.CSharpTranspiler;

internal static class CSharpSources
{
    internal static bool IsEmptyLibrary(ProjectOutputType outputType, int? originCount)
    {
        return outputType == ProjectOutputType.Library && originCount == 0;
    }

    internal static BackendResult? Check(bool emptyLibrary, int sourceCount, int emittedFileCount, DiagnosticBag diagnostics)
    {
        if(emptyLibrary || sourceCount != 0)
        {
            return null;
        }

        diagnostics.ReportTyped(BackendDiagnostics.BuildError, new Absent(AbsenceReason.Unavailable));
        return new BackendResult(false, null, diagnostics.ToImmutableArray(), EmittedFileCount: emittedFileCount);
    }
}