using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// The Tier of each name of one body that writes none, across the runs of the walk (ownership-v3 Requirement 13
/// and design, "One walk"). It reads calls and never a statement: a name is declared by the call that starts its
/// Place, and what it is declared from is what that call moves or lends to it, so the uses table stays the one
/// place that knows what a declaration is. A name follows what its sources can grant, which is the holder table's
/// answer for each of them, and only a local is lowered by a refusal: a pattern name has the Tier its scrutinee
/// is reached through, capped at <c>borrowed</c> (Requirement 10.1), and a <c>with</c> scope is held as
/// Requirement 20 states and raised once where a read under it needs <c>borrowed</c>.
/// </summary>
internal sealed class BodyTiers(CheckedBody body)
{
    private static readonly Holder[] Order = [Holder.Owner, Holder.Borrowed, Holder.Frozen, Holder.ReadonlyRef];

    private readonly Dictionary<object, Name> names = new(ReferenceEqualityComparer.Instance);
    private readonly List<Name> declared = [];
    private readonly HashSet<LocalVariable> started = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Use> lent = [];

    private enum Kind
    {
        Owns,
        Local,
        Pattern,
        Scope,
    }

    public List<(LocalVariable Local, Refusal Refused)> Untiered { get; } = [];

    public ImmutableDictionary<LocalVariable, Holder> Inferred => declared.Where(name => name.Key is LocalVariable)
        .ToImmutableDictionary(name => (LocalVariable)name.Key, name => name.Tier);

    public ImmutableArray<Installed> Context =>
    [
        .. body.Reads.Select(read => new Installed(read.Type, read.Tier)),
        .. declared.Where(name => name is { Kind: Kind.Scope, Takes: false, Key: not LocalVariable }).Select(name => new Installed(name.Key, name.Tier)),
    ];

    public Holder Of(LocalVariable local)
    {
        if(names.TryGetValue(local, out var name))
        {
            return name.Tier;
        }

        return Written(local) ?? (local.IsReceiver ? body.This
            : local.IsClauseBound ? body.Reads.Where(read => ContextKeys.Same(read.Type, local.Type)).Select(read => read.Tier).DefaultIfEmpty(Holder.Frozen).First()
            : Holder.Owner);
    }

    public bool Declares(LocalVariable local)
    {
        return started.Contains(local);
    }

    public bool IsToAName(Use use)
    {
        return lent.Contains(use);
    }

    public void Record(IEnumerable<KeyValuePair<FlowStep, ImmutableArray<Call>>> made)
    {
        lent.Clear();

        foreach(var (step, calls) in made)
        {
            foreach(var call in calls)
            {
                foreach(var start in call.Starts.Where(start => !start.IsField))
                {
                    if(start.Root is LocalVariable begun)
                    {
                        _ = started.Add(begun);
                    }

                    var holds = start.Root is Installed scope ? scope.Scope : start.Root;
                    lent.UnionWith(call.Uses.Where(use => ReferenceEquals(use.Until, holds)));

                    var key = start.Root switch
                    {
                        LocalVariable local when Written(local) is null && local is { IsReceiver: false, IsClauseBound: false, Parameter: null } => local,
                        Installed { Scope: not IMistType } installed => installed.Scope,
                        _ => null,
                    };

                    if(key is null)
                    {
                        continue;
                    }

                    var sources = call.Uses.Where(use => ReferenceEquals(use.Until, key) || (use.Until is null && use.Action == UseAction.Move)).ToList();

                    if(!names.TryGetValue(key, out var name))
                    {
                        name = new Name(key, step.Kind == FlowStepKind.Bind);
                        names.Add(key, name);
                        declared.Add(name);
                    }

                    name.Follows = sources.Count > 0;
                    name.Sources = name.Follows ? sources : name.Sources;
                    if(call.BindingTierLimit is { } limit)
                    {
                        name.Ceiling = Math.Max(name.Ceiling, Array.IndexOf(Order, limit));
                    }
                }
            }
        }
    }

    public bool Settle(BodyView view)
    {
        var settled = false;

        for(var changed = true; changed;)
        {
            changed = false;

            foreach(var name in declared)
            {
                var tier = TierOf(name, view);

                if(tier != name.Tier)
                {
                    name.Tier = tier;
                    changed = settled = true;
                }
            }
        }

        return settled;
    }

    // A scope's Tier depends on no local, so every raise is applied and the body walked again before a local is
    // charged: a local declared under the scope is otherwise lowered for a write the raised scope allows. And a local
    // whose own declaring use is refused by a state that still allows a weaker Lease is the one lowered, since it
    // stands above what its source can grant where it is declared (ownership-v3 design, item 22).
    public bool Charge(IEnumerable<Refusal> refused, BodyView view)
    {
        var found = refused.ToList();
        var raised = false;

        foreach(var refusal in found)
        {
            if(refusal is { Holder: not null, Use: { Role: UseRole.Installed, Action: UseAction.Borrow } read } && Named(read.Place.Root) is { Kind: Kind.Scope, Takes: false, Raised: false } scope)
            {
                scope.Raised = raised = true;
            }
        }

        if(raised && Settle(view))
        {
            return true;
        }

        foreach(var refusal in found)
        {
            if(Charged(refusal) is not { Fits: true } local)
            {
                continue;
            }

            if(local.Tier == Holder.ReadonlyRef)
            {
                local.Fits = false;
                Untiered.Add(((LocalVariable)local.Key, refusal));
                continue;
            }

            local.Ceiling = Array.IndexOf(Order, local.Tier) + 1;
            _ = Settle(view);

            return true;
        }

        return false;
    }

    public UseAction Asked(Use use)
    {
        return IsToAName(use) && Named(use.Until) is not null ? UseAction.LiveView : use.Action;
    }

    public IEnumerable<(object Root, int Depth)> Origins(Place place, int hops = 0)
    {
        return Named(place.Root) is { Follows: true } name && hops < declared.Count
            ? name.Sources.SelectMany(source => Origins(source.Place, hops + 1)).Select(origin => (origin.Root, origin.Depth + place.Path.Length))
            : [(place.Root, place.Path.Length)];
    }

    internal static Holder? Written(LocalVariable local)
    {
        var (ownership, isRef, isReadonly) = local.Parameter is { Modifier: var modifier }
            ? (modifier.Ownership, modifier.IsRef, modifier.IsReadonly)
            : (local.Ownership, local.IsRef, local.IsReadonly);

        return (ownership, isRef, isReadonly) switch
        {
            (OwnershipKind.Borrowed, true, _) => Holder.BorrowedRef,
            (OwnershipKind.Owned, _, _) => Holder.Owner,
            (OwnershipKind.Borrowed, _, _) => Holder.Borrowed,
            (OwnershipKind.Frozen, _, _) => Holder.Frozen,
            (_, true, true) => Holder.ReadonlyRef,
            _ => null,
        };
    }

    private static Holder TierOf(Name name, BodyView view)
    {
        if(name.Kind == Kind.Owns || name is { Kind: Kind.Scope, Takes: true })
        {
            return name.Kind == Kind.Owns ? Order[name.Ceiling] : Holder.Borrowed;
        }

        var first = name.Kind switch
        {
            Kind.Scope => name.Raised ? 1 : 2,
            Kind.Pattern => Math.Max(1, name.Ceiling),
            _ => name.Ceiling,
        };

        return Order.Skip(first).Where(tier => name.Sources.TrueForAll(source => Grants(view, source.Place, tier))).DefaultIfEmpty(Holder.ReadonlyRef).First();
    }

    private static bool Grants(BodyView view, Place source, Holder tier)
    {
        return OwnershipTable.HolderAllows(view.HolderOf(source), OwnershipTable.Lends(tier) ?? UseAction.Move, source.Path.Length);
    }

    private Name? Named(object? root)
    {
        var key = root is Installed installed ? installed.Scope : root;

        return key is not null && names.TryGetValue(key, out var name) ? name : null;
    }

    private Name? Charged(Refusal refusal)
    {
        var state = refusal switch
        {
            { Lent: { } outstanding } => OwnershipTable.Lent(outstanding.Tier),
            { Beside.Action: var beside } when OwnershipTable.Granted(beside) is { } together => OwnershipTable.Lent(together),
            _ => (PlaceState?)null,
        };

        if(state is { } refusing
            && declared.Find(name => name.Kind == Kind.Local && name.Sources.Exists(source => source with { Holder = refusal.Use.Holder } == refusal.Use)) is { } own
            && Order.Skip(Array.IndexOf(Order, own.Tier) + 1).Any(weaker => OwnershipTable.Lends(weaker) is { } lends && OwnershipTable.StateAllows(refusing, lends)))
        {
            return own;
        }

        var maker = refusal switch
        {
            { Lent: { } grant } => Named(grant.Until),
            { Moved: { } moved } => declared.Find(name => name.Sources.Exists(source => source.Action == UseAction.Move && source.Place == moved && ReferenceEquals(source.At, refusal.MovedAt))),
            { Beside: { } other } => Named(other.Until) ?? declared.Find(name => name.Sources.Contains(other)),
            _ => null,
        };

        return maker is { Kind: Kind.Local } ? maker
            : Named(refusal.Use.Place.Root) is { Kind: Kind.Local } through ? through
            : null;
    }

    private sealed class Name(object key, bool binds)
    {
        public object Key { get; } = key;

        public List<Use> Sources { get; set; } = [];

        public bool Follows { get; set; }

        public Holder Tier { get; set; } = Holder.Owner;

        public int Ceiling { get; set; }

        public bool Raised { get; set; }

        public bool Fits { get; set; } = true;

        public bool Takes => Sources.TrueForAll(source => source.Action == UseAction.Move);

        public Kind Kind => Sources.Exists(source => source.Role == UseRole.Installed) ? Kind.Scope
            : !Sources.Exists(source => source.Place.IsField || UsesTable.IsHeldByAName(source.Place)) ? Kind.Owns
            : binds ? Kind.Pattern
            : Kind.Local;
    }
}