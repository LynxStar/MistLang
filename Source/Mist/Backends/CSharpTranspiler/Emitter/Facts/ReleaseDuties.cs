using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal readonly record struct OwnershipMark(object Owner, bool Owned, InvocationExpression? Gate, ArgumentChoice? Choice);

internal sealed partial class ReleaseDuties(FlowGraphs flowGraphs,
    Method method, Block body, TypeSubstitution closing, LifetimePlan plan, CloneDerivation clones,
    object? ownedReceiver, LoanSources? sources, Func<IMistType, bool>? droppable, Func<ConcreteType, bool>? synthesizes, FlowContent content, IReadOnlyList<int>? retained = null)
{
    private readonly BodyLifetimes lifetimes = new(flowGraphs, method, body, closing, plan, clones, ownedReceiver,
        sources, droppable, synthesizes, content, (method as MemberBody)?.Origin as ConcreteType, retained);

    public MethodKey Receiving(MethodKey target, MemberRun run)
    {
        if(target.Declaration.Body is null)
        {
            return target;
        }

        var repeated = run.Site is IndexExpression index && plan.IsRepeated(index);
        var loans = run.Forwarded.Select(i => run.Inputs[i]).Select((input, slot) => (input, slot))
            .Where(pair => pair.input.Source is { } source && RelevantHandoffs.Retained(source, closing.Apply(source.Type, null), repeated))
            .Select(pair => pair.slot);
        return target with { Retained = [.. loans] };
    }

    public bool StatementHolds(Expression site)
    {
        return IndexHandoffs.Repeated(flowGraphs, site) is { } index && plan.IsRepeated(index);
    }

    public bool ProducesFresh(MemberRun run)
    {
        return !run.Query && RelevantHandoffs.ProducesFresh(flowGraphs, run.ReceiverExpression);
    }

    public IEnumerable<int> FreshInputs(MemberRun run)
    {
        return run.Forwarded.Select(i => run.Inputs[i].Source).Select((source, slot) => (source, slot))
            .Where(pair => pair.source is { } value && HeldOperands.IsFreshElement(flowGraphs, value)).Select(pair => pair.slot);
    }

    public IEnumerable<Field> ReplacedFields => lifetimes.ReplacedFields;

    public IEnumerable<EntryHold> Entry()
    {
        return lifetimes.Entry();
    }

    public LifetimeRelease OfReceiver()
    {
        return lifetimes.Receiver;
    }

    public LifetimeRelease Of(Parameter parameter)
    {
        return lifetimes.Of(parameter);
    }

    public Holding EntryOf(Parameter parameter)
    {
        return lifetimes.EntryOf(parameter);
    }

    public (object Owner, LifetimeRelease Release) Installation(WithBlockStatement scope)
    {
        return lifetimes.Installation(scope);
    }

    public LifetimeRelease Element(LocalVariable target)
    {
        return lifetimes.Element(target);
    }

    public LocalHold Local(LocalDeclarationStatement declaration)
    {
        var hold = lifetimes.Local(declaration);
        return hold.UsedTask ? hold with { Release = LifetimeRelease.None, BeforeInitializer = false } : hold;
    }

    public bool EndsYield(IMistType type)
    {
        return lifetimes.EndsYield(type);
    }

    public static ElementChange? Change(Method method)
    {
        return ValueEndings.Change(method, method is MemberBody { SetterFor: Indexer });
    }

    public static ValueEnding.Elements? Collection(IMistType type)
    {
        return ValueEndings.Collection(type);
    }

    public IEnumerable<ConcreteType> CollectionSubtypes(IMistType type)
    {
        return ValueEndings.CollectionSubtypes(type, clones);
    }

    public ValueEnding? Ending(IMistType type)
    {
        return lifetimes.Ending(type);
    }

    public IReadOnlyList<StorageHold> Storage => lifetimes.Storage;

    public LifetimeRelease OfHeld(Expression operand)
    {
        return lifetimes.OfHeld(operand);
    }

    public bool EndsAtStatement(Expression value)
    {
        return lifetimes.EndsAtStatement(value);
    }

    public ReplacementDuty? ReplacementOf(AssignmentExpression assignment)
    {
        return lifetimes.Replacement(assignment);
    }

    public LoanScope Loans(Expression root)
    {
        return lifetimes.Loans.At(root);
    }

    public bool Lends(object? value)
    {
        return lifetimes.Loans.Lends(value);
    }

    public IEnumerable<PatternHold> Bindings(object scope)
    {
        return lifetimes.Bindings(scope);
    }

    public PatternHold? Binding(object site)
    {
        return lifetimes.Binding(site);
    }

    public ArgumentSelection? SelectionOf(Expression value)
    {
        return plan.SelectionOf(value);
    }

    public ArgumentChoice? ChoiceAt(Expression leaf)
    {
        return plan.ArgumentSelectionAt(leaf) is { } selection ? new(selection, selection.ChoiceAt(leaf)) : null;
    }

    public IReadOnlyList<OwnershipMark> MarksAfter(Expression expression, bool atArgument = false)
    {
        return [.. plan.MarksAfter(expression, atArgument).Select(mark => new OwnershipMark(mark.Owner, mark.Owned, mark.Gate, mark.Choice))];
    }

    public bool Marks(object? at, object owner, bool owned)
    {
        if(at is not null && Binding(at) is { } move)
        {
            return ReferenceEquals(owner, owned ? move.Binding : move.Source);
        }

        return at is Expression expression && plan.MarksAfter(expression).Concat(plan.MarksAfter(expression, atArgument: true))
            .Any(mark => ReferenceEquals(mark.Owner, owner) && mark.Owned == owned);
    }

    public bool Rearms(object? at, object owner)
    {
        return at is AssignmentExpression assignment && lifetimes.Replacement(assignment) is { } duty && ReferenceEquals(duty.Owner, owner);
    }

    public bool Fills(object? at, object owner)
    {
        return at is LocalDeclarationStatement declaration ? ReferenceEquals(declaration.Local, owner) && Local(declaration).BeforeInitializer
            : at is Expression leaf && ReferenceEquals(leaf, owner) && ChoiceAt(leaf) is not null && OfHeld(leaf).IsGuarded;
    }

    public IReadOnlyList<SwappedHolding> SwappedAt(SwapExpression swap)
    {
        return plan.SwappedAt(swap);
    }

    public SwappedHolding? Swapped(object? at, object owner)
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
        return lifetimes.ChainHandsOn();
    }

    public bool StoresInto(object? at, object owner)
    {
        return lifetimes.StoresInto(at, owner);
    }

    public bool Delivers(object? at, object owner)
    {
        return (at is ReturnStatement || ReferenceEquals(at, body)) && Builds(owner);
    }

    public bool Builds(object? owner)
    {
        return lifetimes.Builds(owner);
    }
}