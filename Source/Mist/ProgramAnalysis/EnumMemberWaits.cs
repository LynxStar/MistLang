using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal enum EnumReadKind
{
    Converted,
    Kept,
    Possible,
}

[StructLayout(LayoutKind.Auto)]
internal readonly record struct EnumBlocker(EnumMember Member, EnumReadKind Kind);

/// <summary>
/// Which values of an <see cref="EnumMemberDemand"/> group wait for which members. The first value to wait is one
/// whose certain reads would stop its initializer: a converted read does where it finds the member unset, a kept one,
/// which hands the unset variant on, only where making the member would. From then on no working program is left to
/// keep, so a value also waits for any member it may read, and none is computed from an unset variant.
/// </summary>
internal sealed class EnumMemberWaits
{
    private static readonly ConditionalWeakTable<EnumType, HashSet<EnumMember>> LeftUnset = [];

    private readonly EnumMemberDemand demand;
    private readonly Dictionary<EnumMember, List<EnumBlocker>> blockers = [];
    private readonly Dictionary<EnumMember, List<EnumType>> lookups = [];
    private readonly ILookup<object, EnumMember> readers;
    private readonly HashSet<object> unset;

    private EnumMemberWaits(EnumMemberDemand demand, Dictionary<EnumMember, List<Awaited>> reads, HashSet<EnumMember> made, HashSet<EnumMember> stopped)
    {
        this.demand = demand;
        readers = reads.SelectMany(entry => entry.Value.Select(read => (read.On, Reader: entry.Key))).ToLookup(pair => pair.On, pair => pair.Reader);
        unset = Spread<object>(made, on => on is EnumMember member ? readers[on].Append<object>(demand.DeclaringOf(member)) : readers[on]);

        foreach(var (member, awaited) in reads)
        {
            blockers[member] = [.. awaited.Where(read => read.On is EnumMember && unset.Contains(read.On)).Select(read => blocker((EnumMember)read.On, read.Kind))];
            lookups[member] = [.. awaited.Select(read => read.On).OfType<EnumType>().Where(unset.Contains)];
        }

        EnumBlocker blocker(EnumMember on, EnumReadKind kind)
        {
            var stops = stopped.Contains(on) || (kind == EnumReadKind.Converted && made.Contains(on));
            return new EnumBlocker(on, stops ? kind : EnumReadKind.Possible);
        }
    }

    private readonly record struct Awaited(object On, EnumReadKind Kind);

    public static EnumMemberWaits? Of(EnumMemberDemand demand)
    {
        var members = demand.Enums.OrderBy(type => type.FullyQualifiedName, StringComparer.Ordinal).SelectMany(type => type.MembersList).Where(member => member.Value is not null).ToList();
        var made = members.Where(member => !demand.IsRepeatable(member)).ToHashSet();
        var reads = members.ToDictionary(member => member, member => Reads(member, demand)
            .Where(read => !ReferenceEquals(read.On, member)).GroupBy(read => read.On, (on, all) => new Awaited(on, all.Min(read => read.Kind))).ToList());
        var certain = reads.SelectMany(entry => entry.Value.Where(read => read.Kind != EnumReadKind.Possible).Select(read => (read.On, Reader: entry.Key))).ToLookup(pair => pair.On, pair => pair.Reader);
        var stopped = Spread(members.Where(member => reads[member].Exists(read => read.Kind == EnumReadKind.Converted && read.On is EnumMember on && made.Contains(on))), member => certain[member]);

        return stopped.Count == 0 ? null : new EnumMemberWaits(demand, reads, made, stopped);
    }

    public IReadOnlyList<EnumBlocker> Blockers(EnumMember member)
    {
        return blockers[member];
    }

    public IReadOnlyList<EnumType> Lookups(EnumMember member)
    {
        return lookups[member];
    }

    public bool CanWait(EnumMember member)
    {
        return blockers[member].Count > 0 || lookups[member].Count > 0;
    }

    public static bool MayBeLeftUnset(EnumType type, EnumMember member)
    {
        return LeftUnset.GetValue(type, declared => EnumMemberDemand.Of(declared, EnumMemberInlining.Of(declared))?.Waits is { } waits
            ? [.. declared.MembersList.Where(waits.blockers.ContainsKey).Where(waits.CanWait)]
            : []).Contains(member);
    }

    public IReadOnlyList<EnumType> Needed(EnumMember member)
    {
        var needed = Spread([member], from => blockers[from].Where(blocker => blocker.Kind != EnumReadKind.Possible).Select(blocker => blocker.Member));
        return [.. needed.Select(demand.DeclaringOf).Distinct().Where(other => !ReferenceEquals(other, demand.DeclaringOf(member)))];
    }

    public IReadOnlyList<EnumMember> Waiting(EnumMember member)
    {
        return unset.Contains(member) ? [.. readers[member]] : [];
    }

    public IReadOnlyList<EnumMember> Lookers(EnumType type)
    {
        return unset.Contains(type) ? [.. readers[type]] : [];
    }

    public IReadOnlyList<EnumMember> Unset(EnumType type)
    {
        return type.MembersList.FindAll(unset.Contains);
    }

    public bool IsLookedUp(EnumMember member, EnumType type)
    {
        return unset.Contains(member) && readers[type].Any();
    }

    private static IEnumerable<Awaited> Reads(EnumMember member, EnumMemberDemand demand)
    {
        return Reads(member, demand.DeclaringOf(member), demand.InlinedIn(demand.DeclaringOf(member)), demand);
    }

    private static List<Awaited> Reads(EnumMember member, EnumType from, IReadOnlySet<MemberAccessExpression> inlined, EnumMemberDemand demand)
    {
        var reads = new List<Awaited>();

        if(member.Value is not { } value)
        {
            return reads;
        }

        var certain = Certain(value);
        var converted = EnumValueReads.Of(member, from).Where(read => read.IsCertain).Select(read => read.Access).Where(certain.Contains).ToHashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var node in BodyWalker.DescendantsAndSelf(value))
        {
            switch(node)
            {
                case MemberAccessExpression { Member: EnumMemberResult { DeclaringType: EnumType declaring, Member: var named } } read when inlined.Contains(read):
                    reads.AddRange(Reads(named, declaring, inlined, demand).Select(inner => certain.Contains(read) ? inner : inner with { Kind = EnumReadKind.Possible }));
                    break;

                case MemberAccessExpression { Member: EnumMemberResult { DeclaringType: EnumType declaring, Member: var named } } read when demand.Enums.Contains(declaring):
                    var isKept = certain.Contains(read) && demand.IsMadeWhereRead(named);
                    reads.Add(new Awaited(named, converted.Contains(read) ? EnumReadKind.Converted : isKept ? EnumReadKind.Kept : EnumReadKind.Possible));
                    break;

                case CastExpression { LookupParameterType: not null, TargetType: EnumType looked } cast when demand.Enums.Contains(looked):
                    reads.Add(new Awaited(looked, EnumReadKind.Possible));

                    if(!cast.IsConditional && certain.Contains(cast) && looked.MembersList.Find(variant => variant.Value is not null) is { } first)
                    {
                        reads.Add(new Awaited(first, EnumReadKind.Converted));
                    }

                    break;
            }
        }

        return reads;
    }

    private static HashSet<object> Certain(Expression value)
    {
        var certain = new HashSet<object>(ReferenceEqualityComparer.Instance);

        if(!BodyWalker.DescendantsAndSelf(value).Any(node => node is MemberAccessExpression { IsConditional: true }))
        {
            visit(value);
        }

        return certain;

        void visit(object node)
        {
            if(node is Pattern or AsyncBlockExpression or AsyncExpression { IsLift: true } || !certain.Add(node))
            {
                return;
            }

            foreach(var child in EnumMemberOrder.Evaluated(node, deferred: false))
            {
                visit(child);
            }
        }
    }

    private static HashSet<T> Spread<T>(IEnumerable<T> from, Func<T, IEnumerable<T>> next) where T : class
    {
        var reached = from.ToHashSet();
        var pending = new Stack<T>(reached);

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