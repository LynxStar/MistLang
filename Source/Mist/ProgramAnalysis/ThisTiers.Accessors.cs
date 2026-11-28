using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class ThisTiers
{
    /// <summary>
    /// The writes a getter body makes to its receiver, which a getter holds at readonly ref (<see cref="Source"/>): each store,
    /// update, exchange, writable <c>ref</c> alias, by-reference lend or view write of a path of the receiver, read as
    /// <see cref="Needed"/> reads a member's body. Calls and setters are absent: a receiver that cannot serve them is refused at
    /// the call already.
    /// </summary>
    public static IEnumerable<Expression> GetterWrites(object member, object body)
    {
        var receiver = ExtensionReceiver(member);
        var views = new LeaseViews(BodyWalker.DescendantsAndSelf(body));

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var written = node switch
            {
                AssignmentExpression assignment => Deconstructions.Pairs(assignment).Select(pair => pair.Target).Where(target => IsOwnedPath(target, receiver)),
                CompoundAssignmentExpression compound when IsOwnedPath(compound.Target, receiver) => [compound.Target],
                SwapExpression or ReplaceExpression => Exchanges.Written(node).Where(location => IsOwnedPath(location, receiver)),
                LocalDeclarationStatement declaration when RefBound(declaration) is { } bound && IsOwnedPath(bound, receiver) => [bound],
                InvocationExpression or NewExpression => (CallArguments.Of(node, OwnedSlots.Clones) ?? [])
                    .Where(pair => pair.Taken is { IsRef: true, IsReadonly: false } && Locations(SlotBorrowArguments.Location(pair.Argument), body).Any(location => IsOwnedPath(location, receiver)))
                    .Select(pair => pair.Argument),
                _ => [],
            };

            foreach(var target in written.Concat(ViewWrites(node, views, member, receiver)).Distinct(ReferenceEqualityComparer.Instance).Cast<Expression>())
            {
                yield return target;
            }
        }
    }
}