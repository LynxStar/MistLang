using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    private ThisTier ThroughView(object node, LeaseViews views, object member, LocalVariable? receiver)
    {
        return ViewWrites(node, views, member, receiver).Any() || ViewChanges(node, views, receiver) ? ThisTier.Borrowed : ThisTier.None;
    }

    private bool ViewChanges(object node, LeaseViews views, LocalVariable? receiver)
    {
        var changed = node switch
        {
            InvocationExpression { Method: { } callee } invocation when ReceiverOf(invocation) is { } path && IsValue(Requirement.Unrefined(path.Type)) && ChangesOrdinary(callee) => path,
            AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => SetterHolder(pair.Target)).FirstOrDefault(IsStructHolder),
            CompoundAssignmentExpression compound when SetterHolder(compound.Target) is { } holder && IsStructHolder(holder) => holder,
            MemberAccessExpression or IndexExpression => GetterHolder(node),
            _ => null,
        };

        return changed is not null && views.Holders(changed).Any(holders => holders is [_, _, ..] && IsSelf(holders[^1], receiver));
    }

    private static bool IsStructHolder(Expression? holder)
    {
        return holder is not null && IsValue(Requirement.Unrefined(holder.Type));
    }

    private static Expression? SetterHolder(Expression target)
    {
        return target switch
        {
            MemberAccessExpression { Member: PropertyResult { Property: { Modifiers.IsStatic: false, Setter: not null } }, Receiver: var holder } => holder,
            IndexExpression { Indexer.Setter: not null, Receiver: var holder } => holder,
            _ => null,
        };
    }

    private static IEnumerable<Expression> ViewWrites(object node, LeaseViews views, object member, LocalVariable? receiver)
    {
        if((receiver?.Type ?? DeclaringOf(member)) is not { } self || !OwnedTypes.IsOwnedType(self, OwnedSlots.Clones))
        {
            return [];
        }

        var written = LeaseWrites.Of(node, member).Select(write => write.Location).Concat(Exchanges.Written(node));
        return written.Where(location => views.Holders(location).Any(holders => holders is [_, _, ..] && IsSelf(holders[^1], receiver)));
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