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
/// before any other effect, or one whose initializer cannot succeed until this member is set. A lookup cast may
/// read every variant of its enum, so where one leads back to these enums, a
/// member it reaches is left to its own initializer and nothing is initialized ahead of the value. A value that
/// certainly converts a member left unset because it is being made, or because its own value would have to wait,
/// would stop its initializer, so it waits for that member and is made as soon as the member is.
/// </summary>
internal sealed class EnumMemberDemand
{
    private readonly EnumType type;
    private readonly IReadOnlySet<MemberAccessExpression> inlined;
    private readonly Dictionary<EnumMember, EnumType> declaring = [];
    private readonly Dictionary<EnumMember, List<EnumMember>> computedFrom = [];
    private readonly Dictionary<EnumMember, List<EnumMember>> neededBy = [];
    private readonly Dictionary<EnumMember, List<object>> touched = [];
    private readonly Dictionary<EnumType, HashSet<object>> reachedByLookup = [];
    private readonly Dictionary<EnumType, IReadOnlySet<MemberAccessExpression>> inlinedBy;
    private readonly Dictionary<EnumMember, List<EnumMember>> waiting = [];
    private Dictionary<EnumMember, List<EnumMember>>? blockers;

    private EnumMemberDemand(EnumType type, HashSet<EnumType> enums, Dictionary<EnumType, IReadOnlySet<MemberAccessExpression>> inlinedBy)
    {
        this.type = type;
        inlined = inlinedBy[type];
        this.inlinedBy = inlinedBy;
        Enums = enums;

        foreach(var (member, from) in enums.SelectMany(from => from.MembersList.Select(member => (member, from))))
        {
            declaring[member] = from;
            neededBy[member] = [];
        }

        foreach(var (member, from) in declaring)
        {
            computedFrom[member] = [.. Certain(member).SelectMany(read => EnumMemberOrder.Remaining(read, inlinedBy[from]))
                .Select(EnumMemberOrder.Variant).Where(declaring.ContainsKey).Distinct()];
            computedFrom[member].ForEach(needed => neededBy[needed].Add(member));
        }
    }

    public IReadOnlySet<EnumType> Enums { get; }

    public static EnumMemberDemand? Of(EnumType type, IReadOnlySet<MemberAccessExpression> inlined)
    {
        if(!Closure(type, current => Others(current, EnumMemberOrder.Reads)).Contains(type))
        {
            return null;
        }

        var inlinedBy = new Dictionary<EnumType, IReadOnlySet<MemberAccessExpression>> { [type] = inlined };
        var needs = new Dictionary<EnumType, List<EnumType>>();
        var needed = Closure(type, current => needs[current] = remaining(current));

        return needed.Contains(type)
            ? new EnumMemberDemand(type, Closure(type, current => needs.Where(entry => entry.Value.Contains(current)).Select(entry => entry.Key)), inlinedBy)
            : null;

        List<EnumType> remaining(EnumType current)
        {
            if(!inlinedBy.TryGetValue(current, out var written))
            {
                inlinedBy[current] = written = EnumMemberInlining.Of(current);
            }

            return [.. Others(current, member => EnumMemberOrder.Remaining(member, written))];
        }
    }

    public bool IsMadeWhereRead(EnumMember member)
    {
        return declaring.ContainsKey(member)
            && !Closure<object>(member, Touched).OfType<EnumType>().Any(looked => ReachedByLookup(looked).Contains(member));
    }

    public bool IsRepeatable(EnumMember member)
    {
        return EnumMemberInlining.HasNoEffect(member.Value)
            && !(member.Value is { } value && BodyWalker.DescendantsAndSelf(value).Any(node => node is CastExpression { LookupParameterType: not null }))
            && !IsOnLoop(member);
    }

    public IReadOnlyList<EnumType> Ahead(EnumMember member)
    {
        if(member.Value is not { } value || IsOnLoop(member) || Closure<object>(member, Touched).OfType<EnumType>().Any(LeadsBack))
        {
            return [];
        }

        var leading = new List<EnumType>();
        _ = Leads(value, leading);
        var last = leading.FindLastIndex(Enums.Contains);
        var needing = Closure(member, current => neededBy[current]).Select(needs => declaring[needs]).ToHashSet();
        var certain = Closure(member, current => computedFrom[current]).Select(read => declaring[read]);

        return [.. leading.Take(last + 1).Concat(certain.Where(other => needing.Contains(other) && !ReferenceEquals(other, type))).Distinct()];
    }

    public EnumType DeclaringOf(EnumMember member)
    {
        return declaring[member];
    }

    public IReadOnlyList<EnumMember> Blockers(EnumMember member)
    {
        return Blocking().GetValueOrDefault(member) ?? [];
    }

    public IReadOnlyList<EnumMember> Waiting(EnumMember member)
    {
        _ = Blocking();
        return waiting.GetValueOrDefault(member) ?? [];
    }

    private Dictionary<EnumMember, List<EnumMember>> Blocking()
    {
        if(blockers is not null)
        {
            return blockers;
        }

        var converted = declaring.Keys
            .OrderBy(member => declaring[member].FullyQualifiedName, StringComparer.Ordinal).ThenBy(member => declaring[member].MembersList.IndexOf(member))
            .ToDictionary(member => member, Converted);
        var unset = converted.Keys.Where(member => !IsRepeatable(member)).ToHashSet();

        while(converted.Keys.FirstOrDefault(member => !unset.Contains(member) && converted[member].Exists(unset.Contains)) is { } waits)
        {
            _ = unset.Add(waits);
        }

        blockers = converted.ToDictionary(entry => entry.Key, entry => entry.Value.FindAll(unset.Contains));

        foreach(var (member, blocking) in blockers)
        {
            blocking.ForEach(blocker => (waiting.TryGetValue(blocker, out var waits) ? waits : waiting[blocker] = []).Add(member));
        }

        return blockers;
    }

    private List<EnumMember> Converted(EnumMember member)
    {
        return [.. Converted(member, declaring[member], inlinedBy[declaring[member]]).Where(declaring.ContainsKey).Distinct()];
    }

    private static IEnumerable<EnumMember> Converted(EnumMember member, EnumType from, IReadOnlySet<MemberAccessExpression> inlined)
    {
        return EnumValueReads.Of(member, from).Where(read => read.IsCertain)
            .SelectMany(read => inlined.Contains(read.Access) ? Converted(read.Member, read.Declaring, inlined) : [read.Member]);
    }

    private bool IsOnLoop(EnumMember member)
    {
        return Closure<object>(member, Touched).Contains(member);
    }

    private bool Leads(object node, List<EnumType> enums)
    {
        switch(node)
        {
            case MemberAccessExpression { Member: EnumMemberResult } read:
                return EnumMemberOrder.Remaining(read, inlined).All(remaining => Declaring(remaining) is not EnumType other || starts(other));

            case Pattern:
                return false;

            case CastExpression { LookupParameterType: not null, TargetType: EnumType looked } cast:
                return evaluated(cast) && !cast.IsConditional && starts(looked);

            case InvocationExpression { Method: not null } call:
                _ = EnumMemberOrder.Evaluated(call, deferred: false).All(child => ReferenceEquals(child, call.Receiver) ? names(call.Receiver) : Leads(child, enums));
                return false;

            default:
                return evaluated(node)
                    && EnumMemberInlining.IsEffectFree(node)
                    && node is not (SwitchExpression or CoalesceExpression or BinaryExpression { OperatorKind: BinaryOperatorKind.LogicalAnd or BinaryOperatorKind.LogicalOr });
        }

        bool evaluated(object from)
        {
            return EnumMemberOrder.Evaluated(from, deferred: false).All(child => Leads(child, enums));
        }

        bool names(Expression callee)
        {
            return evaluated(callee) && callee is not MemberAccessExpression { IsConditional: true };
        }

        bool starts(EnumType other)
        {
            if(ReferenceEquals(other, type) || !other.Assembly.HasMistSource)
            {
                return true;
            }

            if(!Enums.Contains(other) && LeadsBack(other))
            {
                return false;
            }

            enums.Add(other);
            return true;
        }
    }

    private bool LeadsBack(EnumType looked)
    {
        return ReachedByLookup(looked).OfType<EnumMember>().Any(declaring.ContainsKey);
    }

    private HashSet<object> ReachedByLookup(EnumType looked)
    {
        if(!reachedByLookup.TryGetValue(looked, out var reached))
        {
            reachedByLookup[looked] = reached = Closure<object>(looked, Touched);
        }

        return reached;
    }

    private IEnumerable<object> Touched(object node)
    {
        if(node is not EnumMember member)
        {
            return ((EnumType)node).MembersList;
        }

        if(!touched.TryGetValue(member, out var found))
        {
            touched[member] = found = member.Value is { } value ? [.. TouchedBy(value).Distinct()] : [];
        }

        return found;
    }

    private static IEnumerable<object> TouchedBy(object node)
    {
        if(node is MemberAccessExpression { Member: EnumMemberResult } read)
        {
            return [EnumMemberOrder.Variant(read)];
        }

        var inside = EnumMemberOrder.Evaluated(node, deferred: true).SelectMany(TouchedBy);
        return node is CastExpression { LookupParameterType: not null } cast ? inside.Append(cast.TargetType) : inside;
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
        return type.MembersList.SelectMany(member => reads(member).Select(Declaring).Concat(Unordered(member)))
            .OfType<EnumType>().Where(other => !ReferenceEquals(other, type)).Distinct();
    }

    private static IEnumerable<object?> Unordered(EnumMember member)
    {
        return member.Value is { } value ? BodyWalker.DescendantsAndSelf(value).SelectMany(Unordered) : [];
    }

    private static IEnumerable<object?> Unordered(object node)
    {
        return node switch
        {
            CastExpression { LookupParameterType: not null } cast => [cast.TargetType],
            LambdaExpression lambda => BodyWalker.DescendantsAndSelf(lambda).OfType<MemberAccessExpression>().Where(read => read.Member is EnumMemberResult).Select(Declaring),
            _ => [],
        };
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