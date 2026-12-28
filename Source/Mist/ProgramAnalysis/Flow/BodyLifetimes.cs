using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed class BodyLifetimes(FlowGraphs flowGraphs,
    Method method, Block body, TypeSubstitution closing, LifetimePlan plan, CloneDerivation clones,
    object? receiver, LoanSources? sources, Func<IMistType, bool>? droppable, Func<ConcreteType, bool>? synthesizes,
    FlowContent content, ConcreteType? storageOwner = null, IReadOnlyList<int>? retained = null)
{
    public BodyLoans Loans { get; } = new(body, closing, clones, sources);

    public LifetimeRelease Receiver => receiver is null ? LifetimeRelease.None : plan.ReleaseOf(receiver);

    public IEnumerable<Field> ReplacedFields => method is Constructor ? plan.ReplacementFields : [];

    public IEnumerable<EntryHold> Entry()
    {
        if(receiver is not null)
        {
            yield return new(receiver, Receiver, Holding.Owned);
        }

        foreach(var parameter in method.ParametersList.Where(Holds))
        {
            yield return new(parameter, Of(parameter), plan.EntryOf(parameter));
        }
    }

    public bool ChainHandsOn()
    {
        return method is Constructor constructor && ChainLifetimes.Of(flowGraphs, constructor) is { } chain && chain.AtBody.Values.Any(held => held != Holding.Owned);
    }

    private bool Holds(Parameter parameter)
    {
        return parameter.Modifier is not ({ IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed })
            && Planned(parameter.Type, Close(parameter.Type));
    }

    public LifetimeRelease Of(Parameter parameter)
    {
        var type = Close(parameter.Type);
        if(!Holds(parameter) || retained?.Contains(method.ParametersList.IndexOf(parameter)) == true)
        {
            return LifetimeRelease.None;
        }

        var release = plan.ReleaseOf(parameter);
        if(ValueEndings.IsRelevant(type) && parameter.Type is not TypeParameter { ProjectedOwnership: not null }
            && (!plan.Covers(parameter) || plan.Follows(parameter)) && droppable?.Invoke(type) != false)
        {
            release = plan.Narrowed(parameter, LifetimeRelease.AtExit);
        }

        return Closed(type, release, parameter.Type);
    }

    public static (object Owner, LifetimeRelease Release) Installation(FlowGraphs flowGraphs, WithBlockStatement scope, IMistType type, LifetimePlan plan,
        Func<ConcreteType, bool>? synthesizes)
    {
        if(plan.Tiers.IsView(flowGraphs, scope) || !ValueEndings.EndsInstallation(type, synthesizes))
        {
            return (scope, LifetimeRelease.None);
        }

        return plan.ReleaseAt(scope) ?? (scope, LifetimeRelease.AtExit);
    }

    public (object Owner, LifetimeRelease Release) Installation(WithBlockStatement scope)
    {
        var (owner, release) = Installation(flowGraphs, scope, Close(scope.KeyType), plan, synthesizes);
        var late = release != LifetimeRelease.None && Loans.At(scope.Value).Evaluation.Count > 0;
        return (owner, late ? LifetimeRelease.Guarded : release);
    }

    public LifetimeRelease Element(LocalVariable target)
    {
        return Closed(Close(target.Type), plan.ReleaseOf(target), target.Type);
    }

    public static bool UsedTask(LifetimePlan plan, LocalVariable local)
    {
        return plan.TaskOf(local) is HeldTask.Read or HeldTask.Watched or HeldTask.HandedOn;
    }

    public LocalHold Local(LocalDeclarationStatement declaration)
    {
        var written = declaration.Local.Type;
        var type = Close(written);
        var task = TaskResult.IsTask(OwnedTypes.Unwrapped(type));
        var used = task && UsedTask(plan, declaration.Local);
        var release = Planned(written, type) ? Closed(type, task
            ? plan.Narrowed(declaration.Local, LifetimeRelease.AtExit) : plan.ReleaseOf(declaration), written) : LifetimeRelease.None;
        var late = release != LifetimeRelease.None && declaration.Initializer is { } initial && Loans.At(initial).Evaluation.Count > 0;
        return new(late ? LifetimeRelease.Guarded : release, late, !late && declaration.Initializer is not null, used);
    }

    private IMistType Close(IMistType type)
    {
        return closing.Apply(type, interner: null);
    }

    private bool Planned(IMistType written, IMistType type)
    {
        return ValueEndings.IsOwned(type, clones) || TaskResult.IsTask(OwnedTypes.Unwrapped(type))
            || TypeParameterOccurrences.In(written).Count > 0;
    }

    private LifetimeRelease Closed(IMistType type, LifetimeRelease release, IMistType written)
    {
        if(release == LifetimeRelease.None || TypeParameterOccurrences.In(written).Count == 0)
        {
            return release;
        }

        return ValueEndings.OwesRelease(type) && droppable?.Invoke(type) != false ? release : LifetimeRelease.None;
    }

    public ValueEnding? Ending(IMistType type)
    {
        return ValueEndings.Action(type, synthesizes, clones);
    }

    public bool EndsYield(IMistType type)
    {
        return ValueEndings.Releases(type) || droppable?.Invoke(type) == true;
    }

    public IReadOnlyList<StorageHold> Storage => field ??= [.. Releases()];

    private IEnumerable<StorageHold> Releases()
    {
        if(storageOwner is { } made && Ending(made) is ValueEnding.Storage)
        {
            foreach(var slot in InstanceStorage.Layout(made).SelectMany(InstanceStorage.Of))
            {
                var type = Close(slot.Type);
                if(droppable?.Invoke(type) == true)
                {
                    yield return new(slot, type, LifetimeRelease.AtExit);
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

        if(method is not { Name: "Drop", ParametersList.Count: 0, Modifiers.IsStatic: false, DeclaringType: ConcreteType owner })
        {
            yield break;
        }

        foreach(var slot in InstanceStorage.Of(owner).OrderBy(slot => slot.DeclarationNode?.Span.Start ?? int.MaxValue))
        {
            var type = Close(slot.Type);
            var release = plan.ReleaseOf(slot.Member);
            if(!plan.Covers(slot.Member) && droppable?.Invoke(type) == true)
            {
                release = LifetimeRelease.AtExit;
            }

            if(release != LifetimeRelease.None)
            {
                yield return new(slot, type, release);
            }
        }
    }

    private IEnumerable<StorageHold> Built(ConcreteType built)
    {
        if(droppable is null || !ValueEndings.OwesRelease(built) || Ending(built) is null)
        {
            yield break;
        }

        var stored = BodyWalker.DescendantsAndSelf(body).OfType<AssignmentExpression>()
            .Select(content.FilledSlot).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance);
        foreach(var slot in InstanceStorage.Of(built))
        {
            var held = Close(slot.Type);
            if(droppable(held) && (stored.Contains(slot.Member) || FieldHeldOnEntry(slot.Member) == true))
            {
                yield return new(slot, held, LifetimeRelease.Guarded);
            }
        }
    }

    public bool StoresInto(object? at, object owner)
    {
        return method is Constructor && at is AssignmentExpression assignment && ReferenceEquals(content.FilledSlot(assignment), owner);
    }

    public bool Builds(object? owner)
    {
        return method is Constructor && Storage.Any(slot => ReferenceEquals(slot.Slot.Member, owner));
    }

    public bool? FieldHeldOnEntry(object owner)
    {
        return owner is Field or Property && method is Constructor constructor
            ? ((owner as Field)?.Initializer ?? (owner as Property)?.Initializer) is not null || constructor.ChainKind == ConstructorChainKind.This
            : null;
    }

    public IReadOnlyDictionary<object, Holding> AtExit(object site)
    {
        if(site is Expression)
        {
            return plan.Exits?.Failure(site) ?? ImmutableDictionary<object, Holding>.Empty;
        }

        var state = plan.Exits?.Leaving(site) ?? ImmutableDictionary<object, Holding>.Empty;
        if(method is Constructor && (site is ReturnStatement || ReferenceEquals(site, body)))
        {
            foreach(var hold in Storage)
            {
                state = state.SetItem(hold.Slot.Member, Holding.Unowned);
            }
        }

        return state;
    }

    public PatternHold? Binding(object site)
    {
        if(plan.BindingAt(site) is not { Site: var match } lifetime)
        {
            return null;
        }

        var release = Element(match.Binding);
        return new(match.Pattern, match.Binding, (lifetime as PatternHandoff)?.Holder, release, match.ResumesOnFailure);
    }

    public IEnumerable<PatternHold> Bindings(object scope)
    {
        return plan.Bound(scope).Select(lifetime => Binding(lifetime.Site.Pattern)!);
    }

    public LifetimeRelease OfHeld(Expression operand)
    {
        if(plan.ReleaseOf(operand) is not { IsOwed: true } release || Loans.Lends(operand))
        {
            return LifetimeRelease.None;
        }

        if(plan.Handoffs.Any(move => move.Temporary && ReferenceEquals(move.Holder, operand)))
        {
            return Closed(Close(operand.Type), release, operand.Type);
        }

        return plan.HoldsOperand(operand) && ValueEndings.OwesRelease(Close(operand.Type)) ? release : LifetimeRelease.None;
    }

    public bool EndsAtStatement(Expression value)
    {
        return plan.EndsAtStatement(value) && ValueEndings.OwesRelease(Close(value.Type));
    }

    public ReplacementDuty? Replacement(AssignmentExpression assignment)
    {
        var before = plan.ConstructionBefore(assignment);
        var type = Close(SourceWrite.Of(assignment).Target.Type);
        return before != ConstructionFact.Empty && plan.Replaces(assignment, out var owner) && ValueEndings.OwesRelease(type)
            ? new(owner, before, OwnedTypes.IsReferenceStorage(type), InstallOnFailure: true) : null;
    }
}

internal sealed partial class FlowContent
{
    public object? FilledSlot(AssignmentExpression assignment)
    {
        return new FlowStep(FlowStepKind.Evaluate, assignment).Content(this).Writes
            .FirstOrDefault(write => write.Kind is WriteKind.Assign or WriteKind.TakeDestination or WriteKind.Coalescing)?.Destination.ReceiverSlot;
    }
}