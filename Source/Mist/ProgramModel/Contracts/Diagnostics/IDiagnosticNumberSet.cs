namespace Mist.ProgramModel.Contracts.Diagnostics;

public interface IDiagnosticNumberSet
{
    IDiagnosticNumberSet Union(IDiagnosticNumberSet other);
    IDiagnosticNumberSet Except(IDiagnosticNumberSet other);
}