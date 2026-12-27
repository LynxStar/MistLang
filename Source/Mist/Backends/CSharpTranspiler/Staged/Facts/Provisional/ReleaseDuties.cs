using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts.Provisional;

internal sealed class ReleaseDuties(
    Method method, Block body, TypeSubstitution closing, LifetimePlan plan, CloneDerivation clones,
    object? ownedReceiver, TemporaryOwners? temporaries, Func<IMistType, bool>? droppable, Func<ConcreteType, bool>? synthesizes = null) : IReleaseDuties
{
    private HashSet<Expression>? lent;

    private HashSet<object>? stored;

    private readonly Dictionary<LocalDeclarationStatement, bool> filled = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<Field> ReplacedFields => method is Constructor ? plan.ReplacementFields : [];

    public ReleaseWhen OfReceiver()
    {
        return ownedReceiver is { } owner ? When(plan.ReleaseOf(owner)) : ReleaseWhen.None;
    }

    public bool Holds(Parameter parameter, IMistType closed)
    {
        return Planned(parameter.Type, closed) && parameter.Modifier is not ({ IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed });
    }

    public ReleaseWhen Of(Parameter parameter, IMistType closed)
    {
        if(!Holds(parameter, closed))
        {
            return ReleaseWhen.None;
        }

        var release = plan.ReleaseOf(parameter);
        if(TypeClasses.IsRelevant(closed) && (!plan.Covers(parameter) || plan.Follows(parameter)) && droppable?.Invoke(closed) != false)
        {
            release = plan.Narrowed(parameter, LifetimeRelease.AtExit);
        }

        return When(Closed(closed, release, parameter.Type));
    }

    public OwnershipState EntryOf(Parameter parameter)
    {
        return State(plan.EntryOf(parameter));
    }

    public ReleaseWhen Of(LocalDeclarationStatement declaration, IMistType closed)
    {
        var written = declaration.Local.Type;
        if(!Planned(written, closed))
        {
            return ReleaseWhen.None;
        }

        var release = Closed(closed, TypeClasses.Awaited(closed) is null
            ? plan.ReleaseOf(declaration) : plan.Narrowed(declaration.Local, LifetimeRelease.AtExit), written);
        return release != LifetimeRelease.None && FilledLate(declaration) ? ReleaseWhen.Guarded : When(release);
    }

    public bool TaskUsed(LocalDeclarationStatement declaration)
    {
        return plan.TaskOf(declaration.Local) is HeldTask.Read or HeldTask.Watched or HeldTask.HandedOn;
    }

    /// <summary>
    /// A local whose first value is computed while a lent temporary is alive has that value before the temporary is
    /// ended, so its own release is installed first and it is owned only from the store that fills it.
    /// </summary>
    public bool FilledLate(LocalDeclarationStatement declaration)
    {
        if(!filled.TryGetValue(declaration, out var late))
        {
            late = declaration.Initializer is { } initial && temporaries?.Lent(initial).Any(Owes) == true;
            filled.Add(declaration, late);
        }

        return late;
    }

    public bool EndsInStorage(IMistType type)
    {
        return droppable?.Invoke(type) == true;
    }

    public bool EndsStorage(IMistType type)
    {
        return TypeClasses.Declaration(type) is ConcreteType declared && !Declares(declared) && synthesizes?.Invoke(declared) == true;
    }

    public IEnumerable<(InstanceStorage Slot, IMistType Type, ReleaseWhen Release)> OfStorage()
    {
        if(method is MemberBody { Origin: ConcreteType made } && EndsStorage(made))
        {
            foreach(var slot in InstanceStorage.Layout(made).SelectMany(InstanceStorage.Of))
            {
                var held = closing.Apply(slot.Type, interner: null);
                if(droppable?.Invoke(held) == true)
                {
                    yield return (slot, held, ReleaseWhen.AtExit);
                }
            }

            yield break;
        }

        if(method is Constructor { Modifiers.IsStatic: false, DeclaringType: ConcreteType built })
        {
            foreach(var slot in Built(built))
            {
                yield return slot;
            }

            yield break;
        }

        if(method is not { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType type })
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(type).OrderBy(slot => slot.DeclarationNode?.Span.Start ?? int.MaxValue))
        {
            var closed = closing.Apply(slot.Type, interner: null);
            var release = plan.ReleaseOf(slot.Member);
            if(!plan.Covers(slot.Member) && droppable?.Invoke(closed) == true)
            {
                release = LifetimeRelease.AtExit;
            }

            if(release != LifetimeRelease.None)
            {
                yield return (slot, closed, When(release));
            }
        }
    }

    public ReleaseWhen OfHeld(Expression operand, IMistType closed)
    {
        return plan.HoldsOperand(operand) && TypeClasses.OwesRelease(closed) ? When(plan.ReleaseOf(operand)) : ReleaseWhen.None;
    }

    public bool EndsAtStatement(Expression value, IMistType closed)
    {
        return plan.EndsAtStatement(value) && TypeClasses.OwesRelease(closed);
    }

    public bool Replaces(AssignmentExpression assignment, IMistType closed, out object? owner)
    {
        return plan.Replaces(assignment, out owner) && TypeClasses.OwesRelease(closed);
    }

    public ConstructionState ConstructionBefore(AssignmentExpression assignment)
    {
        return plan.ConstructionBefore(assignment) switch
        {
            ConstructionFact.Empty => ConstructionState.Empty,
            ConstructionFact.Constructed => ConstructionState.Constructed,
            _ => ConstructionState.PathDependent,
        };
    }

    public bool Lends(object? value)
    {
        return value is Expression expression && (lent ??= Lent()).Contains(expression);
    }

    public IReadOnlyList<OwnershipMark> MarksAfter(Expression expression, bool atArgument = false)
    {
        return [.. plan.MarksAfter(expression, atArgument).Select(mark => new OwnershipMark(mark.Owner, mark.Owned, mark.Gate, mark.Choice is not null))];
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

    public bool Fills(object? at, object owner)
    {
        return at is LocalDeclarationStatement declaration && ReferenceEquals(declaration.Local, owner) && FilledLate(declaration);
    }

    public IReadOnlyList<SwapSide> SwappedAt(SwapExpression swap)
    {
        return [.. plan.SwappedAt(swap).Select(side => new SwapSide(side.Owner, side.Source, State(side.Holding)))];
    }

    public SwapSide? Swapped(object? at, object owner)
    {
        if(at is SwapExpression swap)
        {
            foreach(var side in SwappedAt(swap))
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
        return owner is Field or Property && method is Constructor constructor
            ? ((owner as Field)?.Initializer ?? (owner as Property)?.Initializer) is not null || constructor.ChainKind == ConstructorChainKind.This
            : null;
    }

    public bool ChainHandsOn()
    {
        return method is Constructor constructor && ChainLifetimes.Of(constructor) is { } chain && chain.AtBody.Values.Any(held => held != Holding.Owned);
    }

    public bool StoresInto(object? at, object owner)
    {
        return method is Constructor && at is AssignmentExpression assignment && ReferenceEquals(ReceiverSlot(assignment.Target), owner);
    }

    public bool Delivers(object? at, object owner)
    {
        return (at is ReturnStatement || ReferenceEquals(at, body)) && Builds(owner);
    }

    public bool Builds(object? owner)
    {
        return method is Constructor && OfStorage().Any(slot => ReferenceEquals(slot.Slot.Member, owner));
    }

    /// <summary>
    /// Until a constructor returns, nothing else can reach what it stored, so it owes the release of each slot it has
    /// filled so far and hands them all over where it returns.
    /// </summary>
    private IEnumerable<(InstanceStorage Slot, IMistType Type, ReleaseWhen Release)> Built(ConcreteType built)
    {
        if(droppable is null || !TypeClasses.OwesRelease(built) || !(Declares(built) || synthesizes?.Invoke(built) == true))
        {
            yield break;
        }

        stored ??= [.. BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>().Select(assignment => ReceiverSlot(assignment.Target)).OfType<object>()];
        foreach(var slot in InstanceStorage.Of(built))
        {
            var held = closing.Apply(slot.Type, interner: null);
            if(droppable(held) && (stored.Contains(slot.Member) || FieldHeldOnEntry(slot.Member) == true))
            {
                yield return (slot, held, ReleaseWhen.Guarded);
            }
        }
    }

    private static object? ReceiverSlot(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression { Through: null, Field.Modifiers.IsStatic: false } named => named.Field,
            PropertyReferenceExpression { Through: null, Property.Modifiers.IsStatic: false } named => named.Property,
            MemberAccessExpression { Receiver: ThisExpression, Member: FieldResult found } => found.Field,
            MemberAccessExpression { Receiver: ThisExpression, Member: PropertyResult found } => found.Property,
            _ => null,
        };
    }

    private static bool Declares(ConcreteType type)
    {
        return type.MethodsList.Exists(member => member is { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false });
    }

    private bool Owes(Expression value)
    {
        var type = closing.Apply(value.Type, interner: null);
        return TypeClasses.IsOwned(type, clones) && TypeClasses.OwesRelease(type);
    }

    private bool Planned(IMistType written, IMistType closed)
    {
        return TypeClasses.IsOwned(closed, clones) || TypeClasses.Awaited(closed) is not null
            || (TypeParameterOccurrences.In(written).Count > 0 && TypeClasses.Of(closed, clones, owned: true).Class != TypeClass.Unsupported);
    }

    private LifetimeRelease Closed(IMistType closed, LifetimeRelease release, IMistType written)
    {
        if(release == LifetimeRelease.None || TypeParameterOccurrences.In(written).Count == 0)
        {
            return release;
        }

        return TypeClasses.OwesRelease(closed) && droppable?.Invoke(closed) != false ? release : LifetimeRelease.None;
    }

    private HashSet<Expression> Lent()
    {
        var values = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
        if(temporaries is not { } owners)
        {
            return values;
        }

        foreach(var node in BodyWalker.DescendantsAndSelf(body))
        {
            var (root, initializer) = node switch
            {
                ExpressionStatement statement => (statement.Expression, false),
                IfStatement branch => (branch.Condition, false),
                WhileStatement loop => (loop.Condition, false),
                ReturnStatement returned => (returned.Value, false),
                LocalDeclarationStatement declaration => (declaration.Initializer, true),
                LambdaExpression lambda => (lambda.Result, false),
                AsyncExpression { IsLift: true } started => (started.Operand, false),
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

    private static ReleaseWhen When(LifetimeRelease release)
    {
        return release switch
        {
            LifetimeRelease.None => ReleaseWhen.None,
            LifetimeRelease.AtExit => ReleaseWhen.AtExit,
            LifetimeRelease.Guarded => ReleaseWhen.Guarded,
            _ => throw new InvalidOperationException($"Unknown release {release}"),
        };
    }

    private static OwnershipState State(Holding holding)
    {
        return holding switch
        {
            Holding.Owned => OwnershipState.Owned,
            Holding.Unowned => OwnershipState.Unowned,
            Holding.Owned | Holding.Unowned => OwnershipState.Conditional,
            _ => OwnershipState.Unknown,
        };
    }
}