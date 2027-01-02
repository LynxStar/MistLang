using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

/// <summary>
/// A level that may carry using directives: the project's implicit usings
/// (<see cref="AssemblyScope"/>) and a file's own (<see cref="FileScope"/>).
/// <para>
/// Two levels rather than one pool, so a file using shadows a global one instead of conflicting with
/// it. Ambiguity is therefore only ever within a single level.
/// </para>
/// </summary>
internal abstract class ImportingScope(Scope? parent, ProgramModel programModel, DiagnosticBag diagnostics)
    : Scope(parent), IImportLevel
{
    protected ImportList ImportList { get; } = new();

    /// <summary>
    /// Repeats collapse, so importing a namespace twice cannot make it ambiguous with itself.
    /// </summary>
    public void DeclareImport(string namespaceName)
    {
        ImportList.Declare(namespaceName);
    }

    public void WithdrawImport(string namespaceName)
    {
        ImportList.Withdraw(namespaceName);
    }

    public IReadOnlyList<string> Imports => ImportList.Names;

    IMistType IImportLevel.ErrorType => Types.ErrorType.Instance;

    IMistType? IImportLevel.FindType(string namespaceName, string name)
    {
        return programModel.FindType(namespaceName, name);
    }

    /// <summary>
    /// Mist-declared namespaces are tried before CLR-projected ones because the standard library is
    /// declared ONTO the framework it wraps: <c>Standard.Console</c> is an <c>intrinsic</c> declaration
    /// and <c>System.Console</c> is metadata for the same thing, so a file importing both reaches two
    /// distinct types under one name, which a single flat pass can only call ambiguous.
    /// </summary>
    protected LookupResult LookupImports(LookupRequest request)
    {
        return Reported(ImportList.Lookup(request.Name, this), request);
    }

    protected LookupResult Reported(ImportAnswer answer, LookupRequest request)
    {
        // The error type is returned either way, so a caller without a node can report in its own
        // terms.
        if(answer.Conflict is { } conflict && request.LocationNode is { } node)
        {
            (request.Diagnostics ?? diagnostics).ReportAtNodeTyped(ProgramModelDiagnostics.AmbiguousType, node, null, new NameValue(request.Name), new NameValue(conflict.First), new NameValue(conflict.Last));
        }

        return answer.Result;
    }
}