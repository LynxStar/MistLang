using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The bindings of one body that name a value without taking it: a non-moving pattern variable (a type test, a <c>var</c>
/// pattern, a property pattern's own binding, or a binding under one of its field subpatterns) names its scrutinee, and a
/// <c>with</c> binding names what it installs. A binding of a value type is a copy, not a view, and a selection is followed as
/// <see cref="ThisTiers.IsSelection"/> says. A write through such a binding
/// writes the value it names, so <see cref="LeaseWrites"/>, <see cref="LocalDemands"/> and <see cref="ThisTiers"/> follow a
/// written path through one by <see cref="Holders"/>.
/// </summary>
internal sealed class LeaseViews
{
    private readonly Dictionary<LocalVariable, Expression> views = new(ReferenceEqualityComparer.Instance);

    public LeaseViews(IEnumerable<object> nodes, Func<Expression, bool>? installs = null)
    {
        var all = nodes.ToList();
        foreach(var scope in all.OfType<WithBlockStatement>())
        {
            if(scope is { Binding: { } binding, Value: var installed } && (installs?.Invoke(installed) ?? true))
            {
                Add(binding, installed);
            }
        }

        foreach(var site in PatternBindings.Sites(all).Where(site => site is { Moves: false, ThroughFields: true, Pattern: TypeTestPattern or CatchAllPattern or PropertyPattern }))
        {
            Add(site.Binding, site.Scrutinee);
        }
    }

    public Expression? Of(LocalVariable binding)
    {
        return views.GetValueOrDefault(binding);
    }

    public IEnumerable<IReadOnlyList<Expression>> Holders(Expression location, Func<LocalVariable, LocalReferenceExpression, Expression?>? alias = null)
    {
        return Holders(OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(location)), below: false, shared: false, [], alias);
    }

    private IEnumerable<IReadOnlyList<Expression>> Holders(
        Expression current, bool below, bool shared, IReadOnlyList<Expression> held, Func<LocalVariable, LocalReferenceExpression, Expression?>? alias)
    {
        var chain = held.ToList();

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }:
                    below = true;
                    shared = shared || ThisTiers.Shares(receiver);
                    current = OwnershipAnalyzer.Unwrapped(receiver);
                    continue;

                case LocalReferenceExpression { Local: var local } reference when below && !chain.OfType<LocalReferenceExpression>().Any(seen => ReferenceEquals(seen.Local, local)):
                    chain.Add(reference);
                    if((Of(local) ?? alias?.Invoke(local, reference)) is not { } next)
                    {
                        yield return chain;
                        yield break;
                    }

                    current = OwnershipAnalyzer.Unwrapped(next);
                    continue;

                case Expression selection when below && ThisTiers.IsSelection(selection, shared):
                    foreach(var found in OwnershipAnalyzer.Selected(current).SelectMany(leaf => Holders(leaf, below, shared, chain, alias)))
                    {
                        yield return found;
                    }

                    yield break;

                case LocalReferenceExpression:
                    yield return chain;
                    yield break;

                default:
                    if(below)
                    {
                        chain.Add(current);
                    }

                    yield return chain;
                    yield break;
            }
        }
    }

    private void Add(LocalVariable? binding, Expression named)
    {
        if(binding is not null && !ThisTiers.IsValue(binding.Type))
        {
            views[binding] = named;
        }
    }
}