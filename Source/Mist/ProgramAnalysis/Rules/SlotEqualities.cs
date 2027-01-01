using Mist.ProgramAnalysis.Facts;

namespace Mist.ProgramAnalysis.Rules;

internal static class SlotEqualities
{
    private readonly record struct Origin(Value Target, bool NeedsProof, Value First, Value? Second = null);

    public static Bag AtJoin(Bag result, Bag left, Bag right, Dictionary<(Value Before, Value After), Value> pairs, int alternativeCap)
    {
        var merging = left.Alternatives.Length + right.Alternatives.Length > alternativeCap;
        var slots = pairs.Select(pair => new Origin(pair.Value, merging || !ReferenceEquals(pair.Key.Before, pair.Key.After),
            pair.Key.Before, pair.Key.After)).ToList();
        return Keep(result, slots, slots.Where(slot => slot.NeedsProof), left, right);
    }

    public static Bag AtLoop(Bag result, Bag joined, HashSet<Value> retained, HashSet<Value> changed)
    {
        var slots = retained.Select(value => new Origin(value, changed.Contains(value), value)).ToList();
        return Keep(result, slots, changed.Select(value => new Origin(value, true, value)), joined);
    }

    private static Bag Keep(Bag result, IReadOnlyCollection<Origin> slots, IEnumerable<Origin> changed, Bag first, Bag? second = null)
    {
        if(slots.Count < 2)
        {
            return result;
        }

        foreach(var slot in changed)
        {
            var left = CommonCopies(first, slot.First);
            var right = second is null ? null : CommonCopies(second, slot.Second!);
            foreach(var other in slots)
            {
                if(ReferenceEquals(slot.Target, other.Target) || (other.NeedsProof && slot.Target.Id > other.Target.Id))
                {
                    continue;
                }

                if(Proves(first, slot.First, other.First, left)
                    && (second is null || Proves(second, slot.Second!, other.Second!, right!)))
                {
                    result = result.Add(new Fact(new Term(slot.Target).Subtract(new Term(other.Target)), Relation.Equal));
                }
            }
        }

        return result;
    }

    private static HashSet<Value> CommonCopies(Bag bag, Value value)
    {
        return bag.Alternatives.Select(path => bag.EqualValues(value, path)).Aggregate((left, right) => left.Intersect(right)).ToHashSet();
    }

    private static bool Proves(Bag bag, Value value, Value other, HashSet<Value> copies)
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
}