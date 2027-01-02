using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal interface IReceiverCandidates
{
    bool Any(Func<object, bool> matches);
    MemberModifiers Modifiers(object candidate);
    IMistType? Declaring(object candidate);
    void Begin();
    IMistType? Owner { get; }
    IAssembly? Assembly { get; }
    void Collect(Func<object, bool> matches);
    object Original();
    object Selected();
    int Count { get; }
}

internal static class ReceiverCandidates
{
    public static object Filter(IReceiverCandidates input, MemberAdmission admission, IMistType? receiver, bool creation)
    {
        if(!input.Any(candidate => input.Modifiers(candidate).Accessibility == Accessibility.Protected))
        {
            return input.Original();
        }

        input.Begin();
        input.Collect(candidate => Keep(input, admission, receiver, creation, candidate));
        if(creation && input.Count == 0)
        {
            return input.Original();
        }

        return input.Selected();
    }

    private static bool Keep(IReceiverCandidates input, MemberAdmission admission, IMistType? receiver, bool creation, object candidate)
    {
        if(!creation && input.Modifiers(candidate).IsStatic)
        {
            return true;
        }

        if(input.Declaring(candidate) is IMistType declaring)
        {
            var access = input.Modifiers(candidate).Accessibility;
            if(creation)
            {
                return !admission.CreationRefuses(input.Owner, input.Assembly, access, declaring);
            }

            return !admission.ReceiverRefuses(input.Owner, input.Assembly, access, declaring, receiver);
        }

        return true;
    }
}