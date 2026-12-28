using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public FactState Join(FactState left, FactState right)
    {
        return Join(left, right, null);
    }

    private FactState Join(FactState left, FactState right, (Expression Receiver, Value Before, Value After)? call)
    {
        if(left.Bag.Unreachable || right.Bag.Unreachable)
        {
            return left.Bag.Unreachable ? right : left;
        }

        if(ReferenceEquals(left, right))
        {
            return left;
        }

        var joined = Nothing with
        {
            Holders = holders,
            Unseen = holders.Unseen,
            PatternSources = left.PatternSources,
            Kept = Kept(left.Kept, right.Kept),
            StableHolders = left.StableHolders.Intersect(right.StableHolders),
            SeenClosures = left.SeenClosures.Union(right.SeenClosures),
            CompoundInputs = Agreeing(left.CompoundInputs, right.CompoundInputs),
            Results = Agreeing(left.Results, right.Results),
        };
        var mine = new List<Fact>();
        var theirs = new List<Fact>();
        var pairs = new Dictionary<(Value, Value), Value>();
        Value mergeValue(Value before, Value after)
        {
            if(!pairs.TryGetValue((before, after), out var value))
            {
                value = ReferenceEquals(before, after) ? before : flowGraphs.FactValues.Create(before.Type, before.DisplayName, before.Node);
                pairs.Add((before, after), value);
                if(!ReferenceEquals(before, after))
                {
                    mine.Add(new Fact(new Term(value).Subtract(new Term(before)), Relation.Equal));
                    theirs.Add(new Fact(new Term(value).Subtract(new Term(after)), Relation.Equal));
                }
            }

            return value;
        }

        void bind(object holder, Value before, Value after)
        {
            joined = joined with { Bindings = joined.Bindings.Set(holder, mergeValue(before, after)) };
            joined = joined.SetItem(holder, JoinKnowledge(left.Details.GetValueOrDefault(before) ?? Knowledge.Unknown,
                right.Details.GetValueOrDefault(after) ?? Knowledge.Unknown));
        }

        foreach(var holder in left.Bindings.Order)
        {
            if(right.Bindings.Get(holder) is { } after)
            {
                bind(holder, left.Bindings.Values[holder], after);
            }
        }

        if(call is { } receiver)
        {
            var value = mergeValue(receiver.Before, receiver.After);
            joined = joined with { Results = joined.Results.SetItem(receiver.Receiver, new Term(value)) };
        }

        var leftMembers = SlotPaths(left.Bindings);
        var rightMembers = SlotPaths(right.Bindings);
        var pending = new Queue<(Value? Before, Value? After, Value Joined, ImmutableHashSet<Value> Ancestors)>();
        foreach(var ((before, after), value) in pairs)
        {
            pending.Enqueue((before, after, value, ImmutableHashSet<Value>.Empty));
        }

        foreach(var holder in left.Bindings.Order.Concat(right.Bindings.Order))
        {
            if(joined.Bindings.Get(holder) is not null || holders.Unseen.Contains(holder) || !IsStableMember(holder))
            {
                continue;
            }

            var before = left.Bindings.Get(holder);
            var after = right.Bindings.Get(holder);
            if((before ?? after) is { } observed && (before is not null ? leftMembers : rightMembers)[observed].Any())
            {
                var carried = flowGraphs.FactValues.Create(observed.Type, observed.DisplayName, observed.Node);
                joined = joined with { Bindings = joined.Bindings.Set(holder, carried) };
                pending.Enqueue((before, after, carried, ImmutableHashSet<Value>.Empty));
            }
        }

        var slotPairs = new Dictionary<(Value Before, Value After), Value>();
        var expanded = new HashSet<Value>();
        while(pending.TryDequeue(out var path))
        {
            var (before, after, value, ancestors) = path;
            if(before is not null && after is not null)
            {
                if(!expanded.Add(value))
                {
                    continue;
                }
            }
            else if((before ?? after) is { } oneSided)
            {
                if(ancestors.Contains(oneSided))
                {
                    continue;
                }

                ancestors = ancestors.Add(oneSided);
            }

            var firstMembers = before is null ? Enumerable.Empty<MemberHolder>() : leftMembers[before];
            var secondMembers = after is null ? Enumerable.Empty<MemberHolder>() : rightMembers[after];
            foreach(var member in firstMembers.Concat(secondMembers).Select(holder => holder.Member).Distinct())
            {
                var holder = new MemberHolder(value, member);
                var first = before is null ? null : left.Bindings.Get(new MemberHolder(before, member));
                var second = after is null ? null : right.Bindings.Get(new MemberHolder(after, member));
                var slot = IsSlotHolder(holder);
                if(first is not null && second is not null)
                {
                    if(joined.Bindings.Get(holder) is null)
                    {
                        bind(holder, first, second);
                    }

                    if(slot)
                    {
                        _ = slotPairs.TryAdd((first, second), joined.Bindings.Values[holder]);
                    }
                    else
                    {
                        pending.Enqueue((first, second, joined.Bindings.Values[holder], ancestors));
                    }
                }
                else if((first ?? second) is { } observed && !IsTupleField(holder))
                {
                    var carried = flowGraphs.FactValues.Create(observed.Type, observed.DisplayName, observed.Node);
                    joined = joined with { Bindings = joined.Bindings.Set(holder, carried) };
                    if(slot)
                    {
                        joined = joined.SetItem(holder, Knowledge.Unknown with { NeedsSlotFactsOnRead = true });
                        // An unread slot has no predecessor value to link on that path.
                        (first is not null ? mine : theirs).Add(new Fact(new Term(carried).Subtract(new Term(observed)), Relation.Equal));
                    }
                    else
                    {
                        pending.Enqueue((first, second, carried, ancestors));
                    }
                }
            }
        }

        joined = joined with { Details = Carried(left, right, Carried(right, left, joined.Details)) };
        var live = joined.Bindings.Order.Select(holder => joined.Bindings.Values[holder])
            .Concat(joined.Results.Values.SelectMany(term => term.Variables))
            .Concat(joined.CompoundInputs.Values.SelectMany(term => term.Variables));
        var bag = left.Bag.Join(right.Bag, mine, theirs, alternativeCap, live);
        var mayMergeAlternatives = left.Bag.Alternatives.Length + right.Bag.Alternatives.Length > alternativeCap;
        return JoinControlled(joined with { Bag = KeepSlotEqualities(bag, left.Bag, right.Bag, slotPairs, mayMergeAlternatives) }, left, right);
    }

    private static bool IsSlotHolder(object holder)
    {
        return holder is MemberHolder { Member: TypeParameter or AbstractSlot };
    }

    private static ILookup<Value, MemberHolder> SlotPaths(Bindings bindings)
    {
        var members = bindings.Order.OfType<MemberHolder>().ToList();
        var paths = members.Where(holder => IsSlotHolder(holder) || IsTupleField(holder)).ToHashSet();
        if(paths.Count != 0)
        {
            var parents = members.Where(holder => IsStableMember(holder.Member) || IsTupleField(holder)).ToLookup(holder => bindings.Values[holder]);
            var pending = new Queue<Value>(paths.Select(holder => holder.Receiver));
            while(pending.TryDequeue(out var owner))
            {
                foreach(var parent in parents[owner])
                {
                    if(paths.Add(parent))
                    {
                        pending.Enqueue(parent.Receiver);
                    }
                }
            }
        }

        return members.Where(paths.Contains).ToLookup(holder => holder.Receiver);
    }

    private static bool IsTupleField(MemberHolder holder)
    {
        return holder.Member is Field field && TupleStorage.PositionalFields(holder.Receiver.Type).Contains(field);
    }

    private static bool IsStableMember(object member)
    {
        return member switch
        {
            Field field => field.Modifiers.IsReadonly,
            Property property => StableMembers.IsStable(new PropertyResult(property, property.DeclaringType!, [])),
            _ => false,
        };
    }

    private static Bag KeepSlotEqualities(Bag joined, Bag left, Bag right, Dictionary<(Value Before, Value After), Value> slots, bool mayMergeAlternatives)
    {
        if(slots.Count < 2)
        {
            return joined;
        }

        foreach(var ((before, after), value) in slots)
        {
            if(ReferenceEquals(before, after) && !mayMergeAlternatives)
            {
                continue;
            }

            var first = CommonCopies(left, before);
            var second = CommonCopies(right, after);
            foreach(var (other, copy) in slots)
            {
                var otherNeedsProof = mayMergeAlternatives || !ReferenceEquals(other.Before, other.After);
                if(ReferenceEquals(value, copy) || (otherNeedsProof && value.Id > copy.Id))
                {
                    continue;
                }

                if(ProvesSlotEquality(left, before, other.Before, first) && ProvesSlotEquality(right, after, other.After, second))
                {
                    joined = joined.Add(new Fact(new Term(value).Subtract(new Term(copy)), Relation.Equal));
                }
            }
        }

        return joined;
    }

    private static HashSet<Value> CommonCopies(Bag bag, Value value)
    {
        return bag.Alternatives.Select(path => bag.EqualValues(value, path)).Aggregate((left, right) => left.Intersect(right)).ToHashSet();
    }

    private static bool ProvesSlotEquality(Bag bag, Value value, Value other, HashSet<Value> copies)
    {
        if(copies.Contains(other))
        {
            return true;
        }

        if(IntegralTypes.Range(value.Type) is null || IntegralTypes.Range(other.Type) is null)
        {
            return false;
        }

        var equality = new Fact(new Term(value).Subtract(new Term(other)), Relation.Equal);
        return Chain.Prove(bag, equality.Denial(), equality.Term.Variables.ToHashSet()) is Proven;
    }

    // Every use of a capture follows its one Declare, so two paths that both hold it hold it from one step.
    private static ImmutableDictionary<SlotCapture, IntegralSet> Kept(ImmutableDictionary<SlotCapture, IntegralSet> left, ImmutableDictionary<SlotCapture, IntegralSet> right)
    {
        return ReferenceEquals(left, right) ? left
            : right.Aggregate(left, (kept, pair) => kept.SetItem(pair.Key, kept.TryGetValue(pair.Key, out var mine) ? mine.Or(pair.Value) : pair.Value));
    }

    // Text facts hold in every alternative that knows the value. An alternative that never sees it
    // cannot contradict them; retaining them preserves knowledge when that alternative is selected later.
    private static ImmutableDictionary<Value, Knowledge> Carried(FactState side, FactState other, ImmutableDictionary<Value, Knowledge> details)
    {
        foreach(var (value, known) in side.Details)
        {
            if(details.ContainsKey(value) || (known.Literal is null && known.Matches.IsEmpty)
                || (!IsString(value.Type) && Requirement.Unrefined(value.Type).FullyQualifiedName != WellKnownTypes.Regex.FullyQualifiedName))
            {
                continue;
            }

            var text = Knowledge.Unknown with { Literal = known.Literal, Matches = known.Matches };
            if(other.Details.TryGetValue(value, out var theirs) ? Equals(theirs.Literal, known.Literal) && theirs.Matches.SetEquals(known.Matches) : !Mentions(other, value))
            {
                details = details.SetItem(value, text);
            }
        }

        return details;
    }

    private static bool Mentions(FactState state, Value value)
    {
        return state.Bindings.Values.ContainsValue(value) || state.Results.Values.Any(term => term.Variables.Contains(value))
            || state.CompoundInputs.Values.Any(term => term.Variables.Contains(value))
            || state.Bag.Common.Concat(state.Bag.Alternatives.SelectMany(alternative => alternative.Facts)).Any(fact => fact.Term.Variables.Contains(value));
    }

    private static Knowledge JoinKnowledge(Knowledge left, Knowledge right)
    {
        return new Knowledge(left.Values.Or(right.Values), left.Bounds.Intersect(right.Bounds),
            left.Length is { } a && right.Length is { } b ? a.Or(b) : null,
            Equals(left.Slice, right.Slice) ? left.Slice : null,
            left.RefusedSlice && right.RefusedSlice,
            Equals(left.Literal, right.Literal) ? left.Literal : null,
            Equals(left.IndexValue, right.IndexValue) ? left.IndexValue : null,
            left.Real is { } mine && right.Real is { } theirs && mine.Kind == theirs.Kind ? mine.Or(theirs) : null)
        {
            IsAbsent = left.IsAbsent && right.IsAbsent,
            NeedsSlotFactsOnRead = left.NeedsSlotFactsOnRead || right.NeedsSlotFactsOnRead,
            Matches = left.Matches.Intersect(right.Matches),
            MemberResultSlots = left.MemberResultSlots.Union(right.MemberResultSlots),
            PayloadTag = Equals(left.PayloadTag, right.PayloadTag) ? left.PayloadTag : null,
            StampedRefinements = left.StampedRefinements.Intersect(right.StampedRefinements),
        };
    }

    private static ImmutableDictionary<TKey, Term> Agreeing<TKey>(ImmutableDictionary<TKey, Term> left, ImmutableDictionary<TKey, Term> right)
        where TKey : notnull
    {
        if(ReferenceEquals(left, right))
        {
            return left;
        }

        var differing = left.Where(pair => !right.TryGetValue(pair.Key, out var term) || !pair.Value.Equals(term)).Select(pair => pair.Key).ToList();
        return differing.Count == 0 ? left : left.RemoveRange(differing);
    }
}