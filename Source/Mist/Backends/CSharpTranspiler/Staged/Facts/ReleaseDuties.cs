using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ReleaseDuties(
    Method method, Block body, TypeSubstitution closing, LifetimePlan plan, CloneDerivation clones,
    object? ownedReceiver, TemporaryOwners? temporaries, Func<IMistType, bool>? droppable, Func<ConcreteType, bool>? synthesizes = null, BodyContent? view = null) : IReleaseDuties
{
    private readonly BodyLifetimes lifetimes = new(method, body, closing, plan, clones, ownedReceiver,
        temporaries is null ? null : new LoanSources(temporaries.Fresh, temporaries.Lent, temporaries.Initializing, temporaries.InitializerReceivers),
        droppable, synthesizes, view?.Flow ?? new FlowContent(closing), (method as MemberBody)?.Origin as ConcreteType);

    public IEnumerable<Field> ReplacedFields => lifetimes.ReplacedFields;

    public IEnumerable<Parameter> Parameters => lifetimes.Parameters;

    public ReleaseWhen OfReceiver()
    {
        return When(lifetimes.Receiver);
    }

    public ReleaseWhen Of(Parameter parameter)
    {
        return When(lifetimes.Of(parameter));
    }

    public OwnershipState EntryOf(Parameter parameter)
    {
        return State(plan.EntryOf(parameter));
    }

    public LocalRelease Local(LocalDeclarationStatement declaration)
    {
        var hold = lifetimes.Local(declaration);
        return new(When(hold.Release), hold.BeforeInitializer, hold.Acquired, hold.UsedTask);
    }

    public bool EndsYield(IMistType type)
    {
        return lifetimes.EndsYield(type);
    }

    public ReleaseAction? Ending(IMistType type)
    {
        return lifetimes.Ending(type) switch
        {
            ValueEnding.Present present => new ReleaseAction.Present(present.Payload),
            ValueEnding.Await wait => new ReleaseAction.Await(wait.Result, wait.EndResult),
            ValueEnding.Call call => new ReleaseAction.Call(call.Drop, call.Result, call.EndResult, call.Recursive),
            ValueEnding.Storage => new ReleaseAction.Storage(),
            null => null,
            _ => throw new InvalidOperationException("Unknown ending."),
        };
    }

    public IEnumerable<(InstanceStorage Slot, IMistType Type, ReleaseWhen Release)> OfStorage()
    {
        return lifetimes.Storage.Select(slot => (slot.Slot, slot.Type, When(slot.Release)));
    }

    public ReleaseWhen OfHeld(Expression operand)
    {
        return When(lifetimes.OfHeld(operand));
    }

    public bool EndsAtStatement(Expression value)
    {
        return lifetimes.EndsAtStatement(value);
    }

    public Replacement? ReplacementOf(AssignmentExpression assignment)
    {
        return lifetimes.Replacement(assignment) is { } duty
            ? new(duty.Owner, duty.Before == ConstructionFact.PathDependent, duty.TestPresence, duty.InstallOnFailure)
            : null;
    }

    public (IReadOnlyList<Expression> Scope, IReadOnlyList<Expression> Evaluation) Loans(Expression root)
    {
        var scope = lifetimes.Loans.At(root);
        return (scope.Scope, scope.Evaluation);
    }

    public bool Lends(object? value)
    {
        return lifetimes.Loans.Lends(value);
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
        return at is LocalDeclarationStatement declaration && ReferenceEquals(declaration.Local, owner) && lifetimes.Local(declaration).BeforeInitializer;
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
        return lifetimes.FieldHeldOnEntry(owner);
    }

    public bool ChainHandsOn()
    {
        return method is Constructor constructor && ChainLifetimes.Of(constructor) is { } chain && chain.AtBody.Values.Any(held => held != Holding.Owned);
    }

    public bool StoresInto(object? at, object owner)
    {
        return method is Constructor && at is AssignmentExpression assignment && ReferenceEquals(lifetimes.FilledSlot(assignment), owner);
    }

    public bool Delivers(object? at, object owner)
    {
        return (at is ReturnStatement || ReferenceEquals(at, body)) && Builds(owner);
    }

    public bool Builds(object? owner)
    {
        return lifetimes.Builds(owner);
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