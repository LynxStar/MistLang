using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The enums whose initializers still need each other after <see cref="EnumMemberInlining"/>, and how a member
/// of one is computed when a value reads it before its own initializer has reached it. A read that finds its
/// member set stays as it is in any enum, so a program whose initializers already finish keeps its order of
/// effects. What is initialized ahead of a value keeps it too: each is an enum the value would initialize
/// before any other effect, or one whose initializer cannot succeed until this member is set.
/// </summary>
internal static class EnumMemberDemand
{
    public static IReadOnlySet<EnumType> Group(EnumType type)
    {
        if(!Closure(type, current => Others(current, EnumMemberOrder.Reads)).Contains(type))
        {
            return new HashSet<EnumType>();
        }

        var needs = new Dictionary<EnumType, List<EnumType>>();
        var needed = Closure(type, current => needs[current] = remaining(current));

        return needed.Contains(type)
            ? Closure(type, current => needs.Where(entry => entry.Value.Contains(current)).Select(entry => entry.Key))
            : new HashSet<EnumType>();

        static List<EnumType> remaining(EnumType current)
        {
            var inlined = EnumMemberInlining.Of(current);
            return [.. Others(current, member => EnumMemberOrder.Remaining(member, inlined))];
        }
    }

    public static bool IsRepeatable(EnumMember member)
    {
        return EnumMemberInlining.HasNoEffect(member.Value) && !IsOnLoop(member);
    }

    public static IReadOnlyList<EnumType> Ahead(EnumMember member, EnumType type, IReadOnlySet<EnumType> group)
    {
        if(member.Value is not { } value || IsOnLoop(member))
        {
            return [];
        }

        var inlined = EnumMemberInlining.Of(type);
        var leading = new List<MemberAccessExpression>();
        _ = Leads(value, leading);
        var first = declaring(leading);
        var last = first.FindLastIndex(group.Contains);
        var needing = declaring(Certain(member)).Where(other => group.Contains(other) && other.MembersList.Exists(needsMember));

        return [.. first.Take(last + 1).Concat(needing).Distinct()];

        List<EnumType> declaring(IEnumerable<MemberAccessExpression> reads)
        {
            return [.. reads.SelectMany(read => EnumMemberOrder.Remaining(read, inlined)).Select(Declaring).OfType<EnumType>()
                .Where(other => other.Assembly.HasMistSource && !ReferenceEquals(other, type))];
        }

        bool needsMember(EnumMember other)
        {
            return Closure(other, current => Certain(current).Select(EnumMemberOrder.Variant)).Contains(member);
        }
    }

    private static bool IsOnLoop(EnumMember member)
    {
        return Closure(member, current => EnumMemberOrder.Reads(current).Select(EnumMemberOrder.Variant)).Contains(member);
    }

    private static bool Leads(object node, List<MemberAccessExpression> reads)
    {
        switch(node)
        {
            case MemberAccessExpression { Member: EnumMemberResult } read:
                reads.Add(read);
                return true;

            case Pattern:
                return false;

            default:
                return EnumMemberOrder.Evaluated(node, deferred: false).All(child => Leads(child, reads))
                    && EnumMemberInlining.IsEffectFree(node)
                    && node is not (SwitchExpression or CoalesceExpression or BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr });
        }
    }

    private static IEnumerable<MemberAccessExpression> Certain(EnumMember member)
    {
        return member.Value is { } value && !BodyWalker.DescendantsAndSelf(value).Any(node => node is MemberAccessExpression { IsConditional: true })
            ? Certain(value)
            : [];
    }

    private static IEnumerable<MemberAccessExpression> Certain(object node)
    {
        return node switch
        {
            MemberAccessExpression { Member: EnumMemberResult } read => [read],
            Pattern => [],
            _ => EnumMemberOrder.Evaluated(node, deferred: false).SelectMany(Certain),
        };
    }

    private static IEnumerable<EnumType> Others(EnumType type, Func<EnumMember, IEnumerable<MemberAccessExpression>> reads)
    {
        return type.MembersList.SelectMany(reads).Select(Declaring).OfType<EnumType>().Where(other => !ReferenceEquals(other, type));
    }

    private static object? Declaring(MemberAccessExpression read)
    {
        return ((EnumMemberResult)read.Member!).DeclaringType;
    }

    private static HashSet<T> Closure<T>(T from, Func<T, IEnumerable<T>> next) where T : class
    {
        var reached = new HashSet<T>();
        var pending = new Stack<T>([from]);

        while(pending.TryPop(out var current))
        {
            foreach(var found in next(current).Where(reached.Add))
            {
                pending.Push(found);
            }
        }

        return reached;
    }
}