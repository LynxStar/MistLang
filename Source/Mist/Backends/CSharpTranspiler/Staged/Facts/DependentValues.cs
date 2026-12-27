using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed partial class BodyContent
{
    public (TypeParameter Parameter, LiftedType? Constant, bool OnReceiver) ValueOf(TypeParameter slot, Method owner)
    {
        var value = content.ValueOf(slot, owner);
        return (value.Slot, value.Constant, value.OnReceiver);
    }

    public static TypeParameter? CarrierSlot(SlotCapture capture)
    {
        return FlowContent.CarrierSlot(capture);
    }
}