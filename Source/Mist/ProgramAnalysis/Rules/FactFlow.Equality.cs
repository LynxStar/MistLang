using Mist.ProgramAnalysis.Facts;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    public bool Same(FactState left, FactState right)
    {
        if(ReferenceEquals(left, right))
        {
            return true;
        }

        if(left.Bag.Unreachable || right.Bag.Unreachable)
        {
            return left.Bag.Unreachable == right.Bag.Unreachable;
        }

        if(left.Bindings.Values.Count != right.Bindings.Values.Count || left.Results.Count != right.Results.Count
            || left.CompoundInputs.Count != right.CompoundInputs.Count || left.Bag.Common.Length != right.Bag.Common.Length
            || left.Bag.Alternatives.Length != right.Bag.Alternatives.Length || !left.SeenClosures.SetEquals(right.SeenClosures))
        {
            return false;
        }

        var forward = new Dictionary<Value, Value>();
        var backward = new Dictionary<Value, Value>();
        var paired = new List<(Value Mine, Value Theirs)>();
        bool pair(Value mine, Value theirs)
        {
            var exists = forward.TryGetValue(mine, out var mapped);
            if((exists && !ReferenceEquals(mapped, theirs))
                || (backward.TryGetValue(theirs, out var reverse) && !ReferenceEquals(reverse, mine)))
            {
                return false;
            }

            forward[mine] = theirs;
            backward[theirs] = mine;
            if(!exists)
            {
                paired.Add((mine, theirs));
            }

            return ReferenceEquals(mine.Type, theirs.Type);
        }

        bool sameTag(MemberHolder? mine, MemberHolder? theirs)
        {
            return mine is null || theirs is null ? mine is null && theirs is null
                : Equals(mine.Member, theirs.Member) && pair(mine.Receiver, theirs.Receiver);
        }

        bool sameBinding(object holder, object other)
        {
            var mine = left.Bindings.Values[holder];
            if(right.Bindings.Get(other) is not { } theirs
                || ((left.StableHolders.Contains(holder) || right.StableHolders.Contains(other)) && !ReferenceEquals(mine, theirs)) || !pair(mine, theirs))
            {
                return false;
            }

            var a = left.Details.GetValueOrDefault(mine) ?? Knowledge.Unknown;
            var b = right.Details.GetValueOrDefault(theirs) ?? Knowledge.Unknown;
            if(!a.Values.Equals(b.Values) || !a.Bounds.SetEquals(b.Bounds) || !Equals(a.Length, b.Length) || !Equals(a.Slice, b.Slice)
                || a.RefusedSlice != b.RefusedSlice || !Equals(a.Literal, b.Literal) || !Equals(a.IndexValue, b.IndexValue) || !Equals(a.Real, b.Real) || !a.Matches.SetEquals(b.Matches))
            {
                return false;
            }

            return true;
        }

        foreach(var holder in left.Bindings.Order)
        {
            if(holder is not MemberHolder && !sameBinding(holder, holder))
            {
                return false;
            }
        }

        foreach(var (expression, result) in left.Results)
        {
            if(result.Variables is [var mine] && right.Results.GetValueOrDefault(expression)?.Variables is [var theirs]
                && !pair(mine, theirs))
            {
                return false;
            }
        }

        foreach(var member in left.Bindings.Order.OfType<MemberHolder>())
        {
            var owner = forward.GetValueOrDefault(member.Receiver) ?? member.Receiver;
            if(!pair(member.Receiver, owner) || !sameBinding(member, member with { Receiver = owner }))
            {
                return false;
            }
        }

        bool term(Term mine, Term theirs)
        {
            if(mine.Constant != theirs.Constant || mine.Variables.Length != theirs.Variables.Length)
            {
                return false;
            }

            for(var i = 0; i < mine.Variables.Length; i++)
            {
                var value = mine.Variables[i];
                var other = forward.GetValueOrDefault(value) ?? theirs.Variables[i];
                if(!pair(value, other) || mine.Multipliers[i] != theirs.Multiplier(other))
                {
                    return false;
                }
            }

            return true;
        }

        bool facts(IReadOnlyList<Fact> mine, IReadOnlyList<Fact> theirs)
        {
            if(mine.Count != theirs.Count)
            {
                return false;
            }

            for(var i = 0; i < mine.Count; i++)
            {
                if(mine[i].Relation != theirs[i].Relation || mine[i].IsMerged != theirs[i].IsMerged
                    || !Equals(mine[i].Values, theirs[i].Values) || !term(mine[i].Term, theirs[i].Term))
                {
                    return false;
                }
            }

            return true;
        }

        if(!facts(left.Bag.Common, right.Bag.Common))
        {
            return false;
        }

        for(var i = 0; i < left.Bag.Alternatives.Length; i++)
        {
            var mine = left.Bag.Alternatives[i];
            var theirs = right.Bag.Alternatives[i];
            if(mine.IsExhausted != theirs.IsExhausted || !facts(mine.Facts, theirs.Facts))
            {
                return false;
            }
        }

        if(left.Results.Any(entry => !right.Results.TryGetValue(entry.Key, out var other) || !term(entry.Value, other))
            || left.CompoundInputs.Any(entry => !right.CompoundInputs.TryGetValue(entry.Key, out var other) || !term(entry.Value, other)))
        {
            return false;
        }

        for(var i = 0; i < paired.Count; i++)
        {
            if(left.Controlled.Contains(paired[i].Mine) != right.Controlled.Contains(paired[i].Theirs))
            {
                return false;
            }

            var a = left.Details.GetValueOrDefault(paired[i].Mine);
            var b = right.Details.GetValueOrDefault(paired[i].Theirs);
            if(!((a?.IsAbsent ?? false) == (b?.IsAbsent ?? false)
                && (a?.NeedsSlotFactsOnRead ?? false) == (b?.NeedsSlotFactsOnRead ?? false)
                && Equals(a?.Literal, b?.Literal) && (a?.Matches ?? []).SetEquals(b?.Matches ?? [])
                && (a?.MemberResultSlots ?? []).SetEquals(b?.MemberResultSlots ?? [])
                && (a?.StampedRefinements ?? []).SetEquals(b?.StampedRefinements ?? [])
                && sameTag(a?.PayloadTag, b?.PayloadTag)))
            {
                return false;
            }
        }

        return true;
    }
}