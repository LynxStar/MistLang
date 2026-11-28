using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private static ThisTier ThroughView(object node, LeaseViews views, Method method, LocalVariable? receiver)
    {
        if((receiver?.Type ?? method.DeclaringType) is not { } self || !OwnedTypes.IsOwnedType(self, OwnedSlots.Clones))
        {
            return ThisTier.None;
        }

        var written = LeaseWrites.Of(node, method, OwnedSlots.Clones).Select(write => write.Location).Concat(Exchanges.Written(node));
        return written.Any(location => views.Holders(location).ToList() is [_, _, ..] holders && IsSelf(holders[^1], receiver)) ? ThisTier.Borrowed : ThisTier.None;
    }
}