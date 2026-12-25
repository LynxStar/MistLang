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
    public static IReadOnlyList<EnumMember> Of(EnumType type, IReadOnlySet<MemberAccessExpression> inlined)
    {
        return Placed(Placed(type.MembersList, member => Reads(member).Select(Variant)), initializing);

        IEnumerable<EnumMember> initializing(EnumMember member)
        {
            return Remaining(member, inlined).Select(Variant);
        }
    }

    public static IEnumerable<MemberAccessExpression> Remaining(EnumMember member, IReadOnlySet<MemberAccessExpression> inlined)
    {
        return Reads(member).SelectMany(read => Remaining(read, inlined));
    }

    public static IEnumerable<MemberAccessExpression> Remaining(MemberAccessExpression read, IReadOnlySet<MemberAccessExpression> inlined)
    {
        return inlined.Contains(read) ? Remaining(Variant(read), inlined) : [read];
    }

    private static List<EnumMember> Placed(List<EnumMember> members, Func<EnumMember, IEnumerable<EnumMember>> initializing)
    {
        var ordered = new List<EnumMember>(members.Count);
        var entered = new HashSet<EnumMember>();

        return members.TrueForAll(place) ? ordered : members;

        bool place(EnumMember member)
        {
            if(!entered.Add(member))
            {
                return ordered.Contains(member);
            }

            if(!initializing(member).Where(members.Contains).All(place))
            {
                return false;
            }

            ordered.Add(member);
            return true;
        }
    }

    public static IEnumerable<MemberAccessExpression> Reads(EnumMember member)
    {
        return Reads(member, deferred: true);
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
            foreach(var named in Reads(member, deferred: false).Select(Variant).Where(reached.Add))
            {
                pending.Push(named);
            }
        }

        return reached;
    }

    public static EnumMember Variant(MemberAccessExpression read)
    {
        return ((EnumMemberResult)read.Member!).Member;
    }

    private static IEnumerable<MemberAccessExpression> Reads(EnumMember member, bool deferred)
    {
        return member.Value is { } value ? Reads(value, deferred) : [];
    }

    private static IEnumerable<MemberAccessExpression> Reads(object node, bool deferred)
    {
        return node is MemberAccessExpression { Member: EnumMemberResult } read
            ? [read]
            : Evaluated(node, deferred).SelectMany(child => Reads(child, deferred));
    }

    public static IEnumerable<object> Evaluated(object node, bool deferred)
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