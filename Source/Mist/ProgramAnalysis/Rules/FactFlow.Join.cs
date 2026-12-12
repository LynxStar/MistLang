using System.Collections.Immutable;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public FactState Join(FactState left, FactState right)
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
            Unseen = holders.Unseen,
            PatternSources = left.PatternSources,
            Kept = Kept(left.Kept, right.Kept),
            StableHolders = left.StableHolders.Intersect(right.StableHolders),
            CompoundInputs = Agreeing(left.CompoundInputs, right.CompoundInputs),
            Results = Agreeing(left.Results, right.Results),
        };
        var mine = new List<Fact>();
        var theirs = new List<Fact>();
        var pairs = new Dictionary<(Value, Value), Value>();
        void bind(object holder, Value before, Value after)
        {
            if(!pairs.TryGetValue((before, after), out var value))
            {
                value = ReferenceEquals(before, after) ? before : new Value(before.Type, before.DisplayName, before.Node)
                {
                    HasUnreadSlotAlternative = before.HasUnreadSlotAlternative || after.HasUnreadSlotAlternative,
                };
                pairs.Add((before, after), value);
                if(!ReferenceEquals(before, after))
                {
                    mine.Add(new Fact(new Term(value).Subtract(new Term(before)), Relation.Equal));
                    theirs.Add(new Fact(new Term(value).Subtract(new Term(after)), Relation.Equal));
                }
            }

            joined = joined with { Bindings = joined.Bindings.Set(holder, value) };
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

        ILookup<Value, MemberHolder>? leftSlots = null;
        ILookup<Value, MemberHolder>? rightSlots = null;
        var slotPairs = new Dictionary<(Value Before, Value After), Value>();
        foreach(var ((before, after), value) in pairs.ToArray())
        {
            leftSlots ??= SlotHolders(left);
            rightSlots ??= SlotHolders(right);
            foreach(var member in leftSlots[before].Concat(rightSlots[after]).Select(slot => slot.Member).Distinct())
            {
                var holder = new MemberHolder(value, member);
                var first = left.Bindings.Get(new MemberHolder(before, member));
                var second = right.Bindings.Get(new MemberHolder(after, member));
                if(first is not null && second is not null)
                {
                    if(joined.Bindings.Get(holder) is null)
                    {
                        bind(holder, first, second);
                    }

                    _ = slotPairs.TryAdd((first, second), joined.Bindings.Values[holder]);
                }
                else if((first ?? second) is { } observed)
                {
                    // An unread slot has no predecessor value to link on that path.
                    var slot = new Value(observed.Type, observed.DisplayName, observed.Node) { HasUnreadSlotAlternative = true };
                    joined = joined with { Bindings = joined.Bindings.Set(holder, slot) };
                    (first is not null ? mine : theirs).Add(new Fact(new Term(slot).Subtract(new Term(observed)), Relation.Equal));
                }
            }
        }

        joined = joined with { Details = Carried(left, right, Carried(right, left, joined.Details)) };
        var live = joined.Bindings.Order.Select(holder => joined.Bindings.Values[holder])
            .Concat(joined.Results.Values.SelectMany(term => term.Variables))
            .Concat(joined.CompoundInputs.Values.SelectMany(term => term.Variables));
        var bag = left.Bag.Join(right.Bag, mine, theirs, alternativeCap, live);
        return joined with { Bag = KeepSlotEqualities(bag, left.Bag, right.Bag, slotPairs) };
    }

    private static bool IsSlotHolder(object holder)
    {
        return holder is MemberHolder { Member: TypeParameter or AbstractSlot };
    }

    private static ILookup<Value, MemberHolder> SlotHolders(FactState state)
    {
        return state.Bindings.Order.Where(IsSlotHolder).Cast<MemberHolder>().ToLookup(holder => holder.Receiver);
    }

    private static Bag KeepSlotEqualities(Bag joined, Bag left, Bag right, Dictionary<(Value Before, Value After), Value> slots)
    {
        if(slots.Count < 2)
        {
            return joined;
        }

        foreach(var ((before, after), value) in slots.Where(pair => !ReferenceEquals(pair.Key.Before, pair.Key.After)))
        {
            var first = CommonCopies(left, before).ToHashSet();
            var second = CommonCopies(right, after).ToHashSet();
            foreach(var (other, copy) in slots)
            {
                if(!ReferenceEquals(value, copy) && first.Contains(other.Before) && second.Contains(other.After))
                {
                    joined = joined.Add(new Fact(new Term(value).Subtract(new Term(copy)), Relation.Equal));
                }
            }
        }

        return joined;
    }

    private static IEnumerable<Value> CommonCopies(Bag bag, Value value)
    {
        return bag.Alternatives.Select(path => bag.EqualValues(value, path)).Aggregate((left, right) => left.Intersect(right));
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
            Matches = left.Matches.Intersect(right.Matches),
            MemberResultSlots = left.MemberResultSlots.Union(right.MemberResultSlots),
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