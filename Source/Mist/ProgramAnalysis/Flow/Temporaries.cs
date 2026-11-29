using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record Scrutiny(IReadOnlyList<Expression> Held, IReadOnlyList<Expression> Carriers, IReadOnlyList<Expression> Neutral, bool Whole, bool Refused);

internal static class Temporaries
{
    private enum Kind
    {
        Held,
        Temporary,
        Neutral,
        Refused,
    }

    /// <summary>
    /// Each leaf is held, a temporary only the test holds, neutral (no Owned_Value) or not known to be any of them. An assignment
    /// stands for its target, and a field path over a temporary is held by that temporary, its carrier: only a scrutinee
    /// whose temporary leaves are carriers themselves, with nothing held, is <see cref="Scrutiny.Whole"/>.
    /// </summary>
    public static Scrutiny Of(Expression scrutinee, Func<LocalVariable, Expression?> referent, Func<CloneExpression, bool>? elided = null)
    {
        elided ??= LocalOwnership.IsElided;
        var held = new List<Expression>();
        var carriers = new List<Expression>();
        var neutral = new List<Expression>();
        var refused = false;
        var paths = false;

        foreach(var leaf in OwnershipAnalyzer.Selected(scrutinee))
        {
            foreach(var (kind, value, carrier) in Classify(leaf, referent, elided))
            {
                switch(kind)
                {
                    case Kind.Held:
                        held.Add(value);
                        break;
                    case Kind.Temporary:
                        paths |= !ReferenceEquals(value, carrier);
                        if(!carriers.Contains(carrier!, ReferenceEqualityComparer.Instance))
                        {
                            carriers.Add(carrier!);
                        }

                        break;
                    case Kind.Neutral:
                        neutral.Add(value);
                        break;
                    default:
                        refused = true;
                        break;
                }
            }
        }

        return new Scrutiny(held, carriers, neutral, held.Count == 0 && !refused && !paths && carriers.Count != 0, refused);
    }

    private static IEnumerable<(Kind Kind, Expression Value, Expression? Carrier)> Classify(Expression leaf, Func<LocalVariable, Expression?> referent, Func<CloneExpression, bool> elided)
    {
        leaf = OwnershipAnalyzer.Unwrapped(leaf);

        if(leaf is CloneExpression { IsPending: true } clone)
        {
            return elided(clone)
                ? OwnershipAnalyzer.Selected(clone.Source).SelectMany(source => Classify(source, referent, elided))
                : [(Kind.Temporary, leaf, leaf)];
        }

        if(!OwnedSlots.IsOwnedValue(leaf.Type))
        {
            return [(Kind.Neutral, leaf, null)];
        }

        if(ClrBoundary.RefusedResult(leaf, OwnedSlots.Clones))
        {
            return [(Kind.Refused, leaf, null)];
        }

        switch(leaf)
        {
            case AssignmentExpression assignment:
                return Classify(assignment.Target, referent, elided);
            case CompoundAssignmentExpression compound:
                return Classify(compound.Target, referent, elided);
            case LocalReferenceExpression { Local: { IsRef: true, Parameter: null } alias } when referent(alias) is { } aliased:
                return OwnershipAnalyzer.Selected(aliased).SelectMany(source => Classify(source, referent, elided));
            case LocalReferenceExpression or ThisExpression or FieldReferenceExpression:
                return [(Kind.Held, leaf, null)];
            case MemberAccessExpression { Member: FieldResult, Receiver: var receiver }:
                var bases = OwnershipAnalyzer.Selected(receiver).SelectMany(source => Classify(source, referent, elided)).ToList();
                if(bases.Exists(found => found.Kind == Kind.Refused))
                {
                    return [(Kind.Refused, leaf, null)];
                }

                return bases.Count != 0 && bases.TrueForAll(found => found.Kind == Kind.Temporary)
                    ? bases.Select(found => (Kind.Temporary, leaf, found.Carrier))
                    : [(Kind.Held, leaf, null)];
            case var _ when LocalOwnership.Fresh(leaf):
                return [(Kind.Temporary, leaf, leaf)];
            default:
                return [(Kind.Refused, leaf, null)];
        }
    }
}