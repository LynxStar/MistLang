using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private static ThisTier ThroughView(object node, LeaseViews views, object member, LocalVariable? receiver)
    {
        return ViewWrites(node, views, member, receiver).Any() ? ThisTier.Borrowed : ThisTier.None;
    }

    private static IEnumerable<Expression> ViewWrites(object node, LeaseViews views, object member, LocalVariable? receiver)
    {
        if((receiver?.Type ?? DeclaringOf(member)) is not { } self || !OwnedTypes.IsOwnedType(self, OwnedSlots.Clones))
        {
            return [];
        }

        var written = LeaseWrites.Of(node, member, OwnedSlots.Clones).Select(write => write.Location).Concat(Exchanges.Written(node));
        return written.Where(location => views.Holders(location).ToList() is [_, _, ..] holders && IsSelf(holders[^1], receiver));
    }

    private static MemberType? DeclaringOf(object member)
    {
        return member switch
        {
            Method method => method.DeclaringType,
            Property property => property.DeclaringType,
            Indexer indexer => indexer.DeclaringType,
            _ => null,
        };
    }
}