using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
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

        return changed is not null && views.Holders(changed).ToList() is [_, _, ..] holders && IsSelf(holders[^1], receiver);
    }

    private static bool IsStructHolder(Expression? holder)
    {
        return holder is not null && IsValue(Requirement.Unrefined(holder.Type));
    }

    public static bool ReachesSelf(Expression path, LocalVariable? receiver, LeaseViews views)
    {
        var current = OwnershipAnalyzer.Unwrapped(path);
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder }:
                    current = OwnershipAnalyzer.Unwrapped(holder);
                    continue;

                case FieldReferenceExpression { Field.Modifiers.IsStatic: false }:
                    return receiver is null;

                case LocalReferenceExpression { Local: var local } when !IsSelf(current, receiver) && seen.Add(local) && views.Of(local) is { } named:
                    current = OwnershipAnalyzer.Unwrapped(named);
                    continue;

                default:
                    return IsSelf(current, receiver);
            }
        }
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