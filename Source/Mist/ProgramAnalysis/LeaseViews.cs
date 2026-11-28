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
/// <c>with</c> binding names what it installs. A binding of a value type is a copy, not a view. A write through such a binding
/// writes the value it names, so <see cref="LeaseWrites"/>, <see cref="LocalDemands"/> and <see cref="ThisTiers"/> follow a
/// written path through one by <see cref="Holders"/>.
/// </summary>
internal sealed class LeaseViews
{
    private readonly Dictionary<LocalVariable, Expression> views = new(ReferenceEqualityComparer.Instance);

    public LeaseViews(IEnumerable<object> nodes, Func<Expression, bool>? installs = null)
    {
        foreach(var node in nodes)
        {
            switch(node)
            {
                case WithBlockStatement { Binding: { } binding, Value: var installed } when installs?.Invoke(installed) ?? true:
                    Add(binding, installed);
                    break;
                case IsPatternExpression test:
                    Bind(test.Scrutinee, test.Pattern);
                    break;
                case SwitchExpression choice:
                    foreach(var arm in choice.Arms)
                    {
                        Bind(choice.Scrutinee, arm.Pattern);
                    }

                    break;
            }
        }
    }

    public Expression? Of(LocalVariable binding)
    {
        return views.GetValueOrDefault(binding);
    }

    public IEnumerable<Expression> Holders(Expression location, Func<LocalVariable, LocalReferenceExpression, Expression?>? alias = null)
    {
        var current = OwnershipAnalyzer.Unwrapped(SlotBorrowArguments.Location(location));
        var below = false;
        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        while(true)
        {
            switch(current)
            {
                case MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }:
                    below = true;
                    current = OwnershipAnalyzer.Unwrapped(receiver);
                    continue;

                case LocalReferenceExpression { Local: var local } reference when below && seen.Add(local):
                    yield return reference;
                    if((Of(local) ?? alias?.Invoke(local, reference)) is not { } next)
                    {
                        yield break;
                    }

                    current = OwnershipAnalyzer.Unwrapped(next);
                    continue;

                case LocalReferenceExpression:
                    yield break;

                default:
                    if(below)
                    {
                        yield return current;
                    }

                    yield break;
            }
        }
    }

    private void Bind(Expression scrutinee, Pattern pattern)
    {
        switch(pattern)
        {
            case TypeTestPattern { MovesScrutinee: true }:
                break;
            case TypeTestPattern or CatchAllPattern:
                Add(pattern.Binding, scrutinee);
                break;
            case PropertyPattern property:
                Add(property.Binding, scrutinee);
                if(property.TypeTest is { } typeTest)
                {
                    Bind(scrutinee, typeTest);
                }

                foreach(var subpattern in property.Subpatterns.Where(subpattern => subpattern.Member is FieldResult { Field.Modifiers.IsStatic: false }))
                {
                    Bind(scrutinee, subpattern.Pattern);
                }

                break;
            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    Bind(scrutinee, operand);
                }

                break;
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