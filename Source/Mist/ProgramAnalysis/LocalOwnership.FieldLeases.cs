using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private bool Leased(Expression leaf)
    {
        var read = OwnershipAnalyzer.Unwrapped(leaf);
        return read is FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } && OwnedSlots.IsOwnedValue(read.Type) && OwnedSlots.IsOwned(read)
            && Place.Of(read, selfRoot) is { IsRoot: false } place && LeaseRoot(place.Root);
    }

    private bool LeasesField(LocalVariable binding)
    {
        return bindings.TryGetValue(binding, out var installed) && OwnershipAnalyzer.Selected(installed).Any(Leased);
    }

    private bool LeaseRoot(LocalVariable root)
    {
        return ReferenceEquals(root, selfRoot) || IsReceiver(root)
            || (!IsCandidate(root) && !OwnershipAnalyzer.Tracked(root) && ThisTiers.Declared(root) is > ThisTier.None and < ThisTier.Owned)
            || (IsCandidate(root) && Alias(root, settled: false, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance)) is not null);
    }

    /// <summary>
    /// The root a lease copy stands for: a candidate inferred a lease whose every value is one root, <c>this</c>, the
    /// extension receiver, a declared lease or a local the flow tracks, directly or through other such copies. Its fields are
    /// that root's fields (<see cref="Place.Of(Expression, LocalVariable?, Func{LocalVariable, Expression?}?)"/>). Before the
    /// tiers settle only the roots that are leases themselves count, since a copy of an owned local may yet take it. A copy
    /// whose values are several such roots may stand for any of them (<see cref="AliasesOf"/>).
    /// </summary>
    public Expression? AliasOf(LocalVariable local)
    {
        return AliasesOf(local) is [var single] ? single : null;
    }

    public IReadOnlyList<Expression> AliasesOf(LocalVariable local)
    {
        return IsLoan(local) ? Roots(local, settled: true, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance)) ?? [] : [];
    }

    public IReadOnlyList<LocalVariable> CopiesOf(LocalVariable local)
    {
        var chain = new List<LocalVariable>();
        var pending = new Stack<LocalVariable>([local]);

        while(pending.TryPop(out var copy))
        {
            if(demands is null || chain.Exists(known => ReferenceEquals(known, copy)) || !IsLoan(copy))
            {
                continue;
            }

            chain.Add(copy);
            foreach(var leaf in demands.ValuesOf(copy).SelectMany(value => Leaves(value, copy)).Select(OwnershipAnalyzer.Unwrapped).OfType<LocalReferenceExpression>())
            {
                if(IsCandidate(leaf.Local))
                {
                    pending.Push(leaf.Local);
                }
            }
        }

        return chain;
    }

    public IEnumerable<LocalVariable> ContextLenders(LocalVariable local)
    {
        return ContextLenders(local, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance));
    }

    private IEnumerable<LocalVariable> ContextLenders(LocalVariable local, HashSet<LocalVariable> visiting)
    {
        return demands is null || !IsLoan(local) || !visiting.Add(local) ? []
            : demands.ValuesOf(local).SelectMany(value => Leaves(value, local)).Select(OwnershipAnalyzer.Unwrapped).OfType<LocalReferenceExpression>()
                .SelectMany(leaf => leaf.Local.IsContextBound ? [leaf.Local] : ContextLenders(leaf.Local, visiting)).ToList();
    }

    private Expression? Alias(LocalVariable local, bool settled, HashSet<LocalVariable> visiting)
    {
        return Roots(local, settled, visiting) is [var single] ? single : null;
    }

    private List<Expression>? Roots(LocalVariable local, bool settled, HashSet<LocalVariable> visiting)
    {
        if(demands is null || !IsCandidate(local) || !visiting.Add(local))
        {
            return null;
        }

        var roots = new List<Expression>();
        var complete = true;

        foreach(var leaf in demands.ValuesOf(local).SelectMany(value => Leaves(value, local)).Select(OwnershipAnalyzer.Unwrapped))
        {
            IReadOnlyList<Expression>? found = leaf switch
            {
                ThisExpression when selfRoot is not null => [leaf],
                LocalReferenceExpression { Local: var source } when IsReceiver(source) => [leaf],
                LocalReferenceExpression { Local: var source } when IsCandidate(source) => settled && !IsLoan(source) ? [leaf] : Roots(source, settled, visiting),
                LocalReferenceExpression { Local: var source } when !source.IsRef && (LeaseRoot(source) || (settled && OwnershipAnalyzer.Tracked(source))) => [leaf],
                _ => null,
            };

            if(found is null)
            {
                complete = false;
                break;
            }

            foreach(var root in found)
            {
                if(!roots.Exists(known => SameRoot(known, root)))
                {
                    roots.Add(root);
                }
            }
        }

        _ = visiting.Remove(local);
        return complete && roots.Count > 0 ? roots : null;
    }

    private static bool SameRoot(Expression left, Expression right)
    {
        return (left, right) switch
        {
            (ThisExpression, ThisExpression) => true,
            (LocalReferenceExpression a, LocalReferenceExpression b) => ReferenceEquals(a.Local, b.Local),
            _ => false,
        };
    }

    private static ThisTier Capped(ThisTier tier)
    {
        return tier < ThisTier.Borrowed ? tier : ThisTier.Borrowed;
    }
}