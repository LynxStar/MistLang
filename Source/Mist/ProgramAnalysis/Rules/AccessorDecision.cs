using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class AccessorDecision
{
    public static MistDiagnostic? Read(
        PropertyAccessor? getter, MistType? owner, MistAssembly? assembly,
        Accessibility memberAccessibility, MistType? declaring, IMistType? receiver = null)
    {
        if(getter is null)
        {
            return ProgramAnalysisDiagnostics.NoGetAccessor;
        }

        return Visible(owner, assembly, memberAccessibility, declaring, receiver)
            ? Access(getter, owner, assembly, declaring, receiver)
            : null;
    }

    public static MistDiagnostic? Write(
        PropertyAccessor? setter, bool backingField, bool initializing,
        MistType? owner, MistAssembly? assembly, Accessibility memberAccessibility, MistType? declaring,
        IMistType? receiver = null)
    {
        if(backingField)
        {
            return null;
        }

        if(setter is null)
        {
            return ProgramAnalysisDiagnostics.NoSetAccessor;
        }

        if(!Visible(owner, assembly, memberAccessibility, declaring, receiver))
        {
            return null;
        }

        return Access(setter, owner, assembly, declaring, receiver)
            ?? (setter.IsInit && !initializing ? ProgramAnalysisDiagnostics.InitOnlyAssignment : null);
    }

    private static bool Visible(
        MistType? owner, MistAssembly? assembly, Accessibility memberAccessibility, MistType? declaring, IMistType? receiver)
    {
        return declaring is null || (AccessDomains.Reaches(owner, assembly, declaring)
            && AccessDomains.Refusal(owner, assembly, memberAccessibility, declaring, receiver) is null);
    }

    private static MistDiagnostic? Access(
        PropertyAccessor accessor, MistType? owner, MistAssembly? assembly, MistType? declaring, IMistType? receiver)
    {
        return declaring is null || AccessDomains.Refusal(owner, assembly, accessor.Accessibility, declaring, receiver) is null
            ? null : ProgramAnalysisDiagnostics.InaccessibleAccessor;
    }
}