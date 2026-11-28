using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    public PatternSite? PatternOf(LocalVariable local)
    {
        return demands?.PatternOf(local);
    }

    private ThisTier Patterned(LocalVariable local, ThisTier chosen)
    {
        return demands!.PatternOf(local) is null ? chosen : PatternBindings.Cap(chosen, local.Type);
    }
}