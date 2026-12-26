using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

/// <summary>
/// What one request says its body must release, read from the request alone. <see cref="BodyCheck"/> holds the steps
/// against these answers, so nothing here may look at a lowered body.
/// </summary>
internal sealed class ReleaseDuties(BodyRequest request)
{
    private readonly LifetimePlan plan = request.Plan;

    private HashSet<Expression>? lent;

    public LifetimeRelease OfReceiver()
    {
        return request.OwnedReceiver is { } owner ? plan.ReleaseOf(owner) : LifetimeRelease.None;
    }

    public LifetimeRelease Of(Parameter parameter, IMistType closed)
    {
        if(!Planned(parameter.Type, closed) || parameter.Modifier is { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed })
        {
            return LifetimeRelease.None;
        }

        var release = plan.ReleaseOf(parameter);
        if(TypeClasses.IsRelevant(closed) && (!plan.Covers(parameter) || plan.Follows(parameter)) && request.Droppable?.Invoke(closed) != false)
        {
            release = plan.Narrowed(parameter, LifetimeRelease.AtExit);
        }

        return Closed(closed, release, parameter.Type);
    }

    public bool OwnedOnEntry(Parameter parameter)
    {
        return plan.EntryOf(parameter) == Holding.Owned;
    }

    public LifetimeRelease Of(LocalDeclarationStatement declaration, IMistType closed)
    {
        var written = declaration.Local.Type;
        return Planned(written, closed) ? Closed(closed, plan.ReleaseOf(declaration), written) : LifetimeRelease.None;
    }

    public IEnumerable<(object Member, LifetimeRelease Release)> OfStorage()
    {
        if(request.Method is not { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType type })
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(type))
        {
            var release = plan.ReleaseOf(slot.Member);
            if(!plan.Covers(slot.Member) && request.Droppable?.Invoke(request.Closing.Apply(slot.Type, interner: null)) == true)
            {
                release = LifetimeRelease.AtExit;
            }

            if(release != LifetimeRelease.None)
            {
                yield return (slot.Member, release);
            }
        }
    }

    public LifetimeRelease OfHeld(Expression operand, IMistType closed)
    {
        return plan.HoldsOperand(operand) && TypeClasses.OwesRelease(closed) ? plan.ReleaseOf(operand) : LifetimeRelease.None;
    }

    public bool EndsAtStatement(Expression value, IMistType closed)
    {
        return plan.EndsAtStatement(value) && TypeClasses.OwesRelease(closed);
    }

    public bool Replaces(AssignmentExpression assignment, IMistType closed, out object? owner)
    {
        return plan.Replaces(assignment, out owner) && TypeClasses.OwesRelease(closed);
    }

    public bool Lends(object? value)
    {
        return value is Expression expression && (lent ??= Lent()).Contains(expression);
    }

    public bool Marks(object? at, object owner, bool owned)
    {
        return at is Expression expression && plan.MarksAfter(expression).Concat(plan.MarksAfter(expression, atArgument: true))
            .Any(mark => ReferenceEquals(mark.Owner, owner) && mark.Owned == owned);
    }

    public bool Rearms(object? at, object owner)
    {
        return at is AssignmentExpression assignment && plan.Replaces(assignment, out var replaced) && ReferenceEquals(replaced, owner);
    }

    public SwappedHolding? Swapped(object? at, object owner)
    {
        if(at is SwapExpression swap)
        {
            foreach(var side in plan.SwappedAt(swap))
            {
                if(ReferenceEquals(side.Owner, owner))
                {
                    return side;
                }
            }
        }

        return null;
    }

    public bool? FieldHeldOnEntry(object owner)
    {
        return owner is Field field && request.Method is Constructor constructor
            ? field.Initializer is not null || constructor.ChainKind == ConstructorChainKind.This
            : null;
    }

    private bool Planned(IMistType written, IMistType closed)
    {
        return TypeClasses.IsOwned(closed, request.Clones)
            || (TypeParameterOccurrences.In(written).Count > 0 && TypeClasses.Of(closed, request.Clones, owned: true).Class != TypeClass.Unsupported);
    }

    private LifetimeRelease Closed(IMistType closed, LifetimeRelease release, IMistType written)
    {
        if(release == LifetimeRelease.None || TypeParameterOccurrences.In(written).Count == 0)
        {
            return release;
        }

        return TypeClasses.OwesRelease(closed) && request.Droppable?.Invoke(closed) != false ? release : LifetimeRelease.None;
    }

    private HashSet<Expression> Lent()
    {
        var values = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        if(request.Temporaries is not { } owners)
        {
            return values;
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(request.Body))
        {
            var (root, initializer) = node switch
            {
                ExpressionStatement statement => (statement.Expression, false),
                IfStatement branch => (branch.Condition, false),
                WhileStatement loop => (loop.Condition, false),
                ReturnStatement returned => (returned.Value, false),
                LocalDeclarationStatement declaration => (declaration.Initializer, true),
                _ => (null, false),
            };

            foreach(var value in node is ForStatement repeated ? [repeated.Condition, repeated.Iterator] : new[] { root })
            {
                if(value is null)
                {
                    continue;
                }

                values.UnionWith(owners.Fresh(value));
                values.UnionWith(owners.Lent(value));
                if(initializer)
                {
                    values.UnionWith(owners.Initializing(value).Except(owners.InitializerReceivers(value)));
                }
            }
        }

        return values;
    }
}