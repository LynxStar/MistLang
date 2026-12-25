using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The reads of other enums' members that an enum's own values must hold written out. The target runs a
/// type's initializer whole, so when two enums read each other no order of their fields sets each one in
/// time. A read stays a read where its enum does not lead back here, where its value would be computed
/// twice, and where the variant itself is kept rather than its value. Writing one out also moves no
/// effect, except in an enum one of whose values needs a later one through another enum: as reads, those
/// stop its initializer every time, so no working program has an order of effects to keep.
/// </summary>
internal static class EnumMemberInlining
{
    public static IReadOnlySet<MemberAccessExpression> Of(EnumType type)
    {
        var inlined = new HashSet<MemberAccessExpression>(ReferenceEqualityComparer.Instance);
        var order = EnumMemberOrder.Of(type, inlined).ToList();
        var neverFinishes = type.MembersList.Exists(member => EnumValueReads.Of(member, type).Any(read => read.IsCertain && needsLater(member, read)));
        var hasEffects = !type.MembersList.TrueForAll(member => HasNoEffect(member.Value)) || anyOtherComputes(Reachable(type, type));

        foreach(var member in type.MembersList)
        {
            writeOut(member, member, type);
        }

        return inlined;

        void writeOut(EnumMember reader, EnumMember from, EnumType declaring)
        {
            foreach(var read in EnumValueReads.Of(from, declaring).Where(read => isWrittenOut(reader, read) && inlined.Add(read.Access)))
            {
                writeOut(reader, read.Member, read.Declaring);
            }
        }

        bool isWrittenOut(EnumMember reader, EnumValueRead read)
        {
            if(ReferenceEquals(read.Declaring, type) || !IsRepeatable(read.Member.Value))
            {
                return false;
            }

            var reached = Reachable(read.Declaring, type);

            return reached.Contains(type)
                && (neverFinishes || (!anyOtherComputes(reached) && !(hasEffects && needsLater(reader, read))));
        }

        bool needsLater(EnumMember reader, EnumValueRead read)
        {
            return ReachedThrough(read, type).Any(needed => order.IndexOf(needed) > order.IndexOf(reader));
        }

        bool anyOtherComputes(IEnumerable<EnumType> enums)
        {
            return enums.Any(other => !ReferenceEquals(other, type) && !other.MembersList.TrueForAll(member => IsRepeatable(member.Value)));
        }
    }

    private static IEnumerable<EnumMember> ReachedThrough(EnumValueRead read, EnumType type)
    {
        return ReferenceEquals(read.Declaring, type) || !IsRepeatable(read.Member.Value)
            ? []
            : EnumValueReads.Of(read.Member, read.Declaring)
                .SelectMany(next => ReferenceEquals(next.Declaring, type) ? [next.Member] : ReachedThrough(next, type));
    }

    private static HashSet<EnumType> Reachable(EnumType from, EnumType until)
    {
        var reached = new HashSet<EnumType> { from };
        var pending = new Stack<EnumType>(reached);

        while(pending.TryPop(out var current))
        {
            foreach(var named in current.MembersList.SelectMany(EnumMemberOrder.Reads).Select(read => ((EnumMemberResult)read.Member!).DeclaringType).OfType<EnumType>())
            {
                if(reached.Add(named) && !ReferenceEquals(named, until))
                {
                    pending.Push(named);
                }
            }
        }

        return reached;
    }

    public static bool HasNoEffect(Expression? value)
    {
        return value is null || BodyWalker.DescendantsAndSelf(value).All(IsEffectFree);
    }

    public static bool IsEffectFree(object node)
    {
        return node is LiteralExpression or TypeReferenceExpression
            or MemberAccessExpression { Member: EnumMemberResult } or CastExpression { Operator: null }
            or UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } or BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } }
            or CoalesceExpression or IsPatternExpression or SwitchExpression or SwitchArm or Pattern;
    }

    private static bool IsRepeatable(Expression? value)
    {
        return value switch
        {
            null or LiteralExpression => true,
            MemberAccessExpression { IsConditional: false, Member: EnumMemberResult } => true,
            CastExpression { Operator: null, LookupParameterType: null } cast => IsRepeatable(cast.Operand),
            UnaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } unary => IsRepeatable(unary.Operand),
            BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr } => false,
            BinaryExpression { Operator: null or { Modifiers.IsIntrinsic: true } } binary => IsRepeatable(binary.Left) && IsRepeatable(binary.Right),
            _ => false,
        };
    }
}