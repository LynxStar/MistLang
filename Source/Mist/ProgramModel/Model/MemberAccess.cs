using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model;

internal static class MemberAccess
{
    internal static MemberAdmission Admission { get; } = new(new ParameterAncestry());

    public static bool Admits(
        MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring, IMistType? receiver = null)
    {
        return Admission.Admits(owner, assembly, accessibility, declaring, receiver);
    }

    public static bool ReceiverRefuses(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring, IMistType? receiver)
    {
        return Admission.ReceiverRefuses(owner, assembly, accessibility, declaring, receiver);
    }

    public static bool CreationRefuses(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring)
    {
        return Admission.CreationRefuses(owner, assembly, accessibility, declaring);
    }

    public static bool IsOrDerivesFrom(IMistType receiver, MistType ancestor)
    {
        return Admission.IsOrDerivesFrom(receiver, ancestor);
    }

    private sealed class ParameterAncestry : IParameterAncestry
    {
        public bool HasPath(ITypeParameter parameter, IClassType ancestor)
        {
            return Ancestry.PathTo((TypeParameter)parameter, (ClassType)ancestor) is not null;
        }
    }
}