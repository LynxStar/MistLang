using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The target initializes an enum's members in the order they are written out, so a member whose value
/// names a later one must follow it there. A loop that only a deferred operand closes may never run:
/// it is not refused, and keeps the declared order.
/// </summary>
internal static class EnumMemberOrder
{
    public static IReadOnlyList<EnumMember> Of(EnumType type)
    {
        var ordered = new List<EnumMember>(type.MembersList.Count);
        var entered = new HashSet<EnumMember>();

        return type.MembersList.TrueForAll(place) ? ordered : type.MembersList;

        bool place(EnumMember member)
        {
            if(!entered.Add(member))
            {
                return ordered.Contains(member);
            }

            if(!Named(member, deferred: true).Where(type.MembersList.Contains).All(place))
            {
                return false;
            }

            ordered.Add(member);
            return true;
        }
    }

    public static EnumMember? Circular(EnumType type)
    {
        return type.MembersList.Find(member => Reached(member).Contains(member));
    }

    private static HashSet<EnumMember> Reached(EnumMember from)
    {
        var reached = new HashSet<EnumMember>();
        var pending = new Stack<EnumMember>([from]);

        while(pending.TryPop(out var member))
        {
            foreach(var named in Named(member, deferred: false).Where(reached.Add))
            {
                pending.Push(named);
            }
        }

        return reached;
    }

    private static IEnumerable<EnumMember> Named(EnumMember member, bool deferred)
    {
        return member.Value is { } value ? Named(value, deferred) : [];
    }

    private static IEnumerable<EnumMember> Named(object node, bool deferred)
    {
        return node is MemberAccessExpression { Member: EnumMemberResult { Member: var named } }
            ? [named]
            : Evaluated(node, deferred).SelectMany(child => Named(child, deferred));
    }

    private static IEnumerable<object> Evaluated(object node, bool deferred)
    {
        return node switch
        {
            LambdaExpression => [],
            SwitchExpression choice when !deferred => [choice.Scrutinee],
            CoalesceExpression fallback when !deferred => [fallback.Left],
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } test when !deferred => [test.Left],
            _ => BodyWalker.ChildrenOf(node),
        };
    }
}