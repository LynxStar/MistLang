using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using ValueOperands = Mist.ProgramModel.Model.Expressions.Operands;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private readonly record struct FieldChanges(bool Mutable, bool ByRef, bool All)
    {
        public bool Includes(object holder)
        {
            return holder switch
            {
                Field field => Mutable && (All || !field.Modifiers.IsReadonly),
                LocalVariable { Parameter.Modifier.IsRef: true } => ByRef,
                _ => false,
            };
        }
    }

    private readonly record struct ChangedPlace(Expression Target, WriteReach Reach, ImmutableArray<Expression> Referents)
    {
        public ResolvedPlace Resolve(ref FactState state, FactReading reading)
        {
            var holder = reading.Holder(ref state, Target);
            if(Referents.IsEmpty)
            {
                return new(holder, [], Reach);
            }

            var named = ImmutableArray.CreateBuilder<object>();
            foreach(var referent in Referents)
            {
                if(reading.Holder(ref state, referent) is { } other)
                {
                    named.Add(other);
                }
            }

            return new(holder, named.ToImmutable(), Reach);
        }
    }

    private readonly record struct ResolvedPlace(object? Holder, ImmutableArray<object> Referents, WriteReach Reach)
    {
        public bool Affects(object holder, BodyHolders holders)
        {
            return Reach.Covers(holder) || (Holder is not null && names(Holder)) || Referents.Any(names);

            bool names(object written)
            {
                return Equals(written, holder) || holders.AliasesOf(written).Contains(holder);
            }
        }
    }

    private readonly record struct StoreChange(ChangedPlace Place, Expression Value, bool Recovery);

    private sealed record StepChanges(FieldChanges Fields, LocalVariable? StructReceiver,
        ImmutableArray<LocalVariable> ImplicitReceivers, ImmutableArray<Expression> ObjectReceivers,
        ImmutableArray<ChangedPlace> Arguments, ImmutableArray<StoreChange> Stores, WriteReach Called)
    {
        public bool HasWrites => Fields.Mutable || !ImplicitReceivers.IsEmpty || !ObjectReceivers.IsEmpty
            || !Arguments.IsEmpty || !Stores.IsEmpty || !ReferenceEquals(Called, WriteReach.Nothing);

        public bool Affects(object holder, FactState incoming, FactFlow flow)
        {
            return Fields.Includes(holder) || Called.Covers(holder)
                || Stores.Any(store => !store.Recovery && affects(store.Place)) || Arguments.Any(affects);

            bool affects(ChangedPlace place)
            {
                return place.Resolve(ref incoming, flow.reading).Affects(holder, flow.holders);
            }
        }
    }

    private sealed class ChangeIndex
    {
        private readonly BodyHolders holders;
        private readonly FieldEffects effects;
        private readonly FlowContent content = FlowContent.Open();
        private readonly Dictionary<FlowStep, StepChanges> descriptions = [];
        private readonly Dictionary<object, IndexExpression> countedIndexes = new(ReferenceEqualityComparer.Instance);

        public ChangeIndex(FlowGraph? graph, BodyHolders holders, FieldEffects effects)
        {
            this.holders = holders;
            this.effects = effects;
            foreach(var step in graph?.Blocks.SelectMany(block => block.Steps) ?? [])
            {
                if(ImplicitReceiverCalls.CountedIndex(step.Node) is { } index)
                {
                    countedIndexes[index.Index] = index;
                }
            }

            Loops = LoopChanges.Of(graph, At);
        }

        public IReadOnlyDictionary<FlowBlock, LoopChanges> Loops { get; }

        public StepChanges At(FlowStep step)
        {
            if(!descriptions.TryGetValue(step, out var changes))
            {
                changes = Describe(step);
                descriptions.Add(step, changes);
            }

            return changes;
        }

        private StepChanges Describe(FlowStep step)
        {
            var implicitReceivers = ImplicitReceivers(step);
            if(step is { Kind: FlowStepKind.Run, Node: CompoundAssignmentExpression compound })
            {
                var target = SourceUse.Of(SourceWrite.Of(compound).Target);
                var getter = step.Content(content).Runs.FirstOrDefault(run => run.Kind == RunKind.Get && run.Member == target.Access.Slot.Owner);
                var changes = getter?.Member is { } member ? GetterFields(member) : Fields(target);
                return new(changes, changes.Mutable ? Owned(target.Access.Place.Receiver) : null, implicitReceivers,
                    [.. ObjectReceivers(target, changes, [])], [], [], WriteReach.Nothing);
            }

            var runs = step.Node is NewExpression
                ? step.Kind is FlowStepKind.Run or FlowStepKind.Evaluate && step.Content(content).Runs.Any(run => run.Kind == RunKind.Construct)
                : step is { Kind: FlowStepKind.Evaluate, Node: Expression or ObjectInitializerAssignment { IsTargetFailed: false } };
            if(!runs)
            {
                return new(default, null, implicitReceivers, [], [], [], WriteReach.Nothing);
            }

            var use = SourceUse.Of(step.Node);
            var receiver = use.Update is { } write ? SourcePlace.Of(write.Target).Receiver : use.Access.Place.Receiver;
            var fields = Fields(use);
            var local = fields.Mutable ? Owned(receiver) : null;
            var recovery = use.Update is { Recovery: true };
            var writes = recovery ? use.Writes : content.WriteAt(step).Stores;
            var stores = writes.Select(store => new StoreChange(Place(store.Target), store.Value, recovery)).ToImmutableArray();
            var arguments = WriteEffects.MayOverwrite(step.Node).Select(Place);
            var called = step.Node is Expression expression ? holders.Called(expression) : WriteReach.Nothing;
            return new(fields, local, implicitReceivers, [.. ObjectReceivers(use, fields, stores)], [.. arguments], stores, called);
        }

        private FieldChanges GetterFields(object member)
        {
            var writes = !effects.KeepsReceiver(member);
            return new(writes, writes, false);
        }

        private FieldChanges Fields(SourceUse use)
        {
            if(use.Update?.Target is ThisExpression)
            {
                return new(true, true, true);
            }

            // The store conservatively ends facts re-established by the operand when the getter may write.
            var getter = use.Update is { Kind: WriteKind.Compound }
                ? At(new FlowStep(FlowStepKind.Run, use.Site)).Fields : default;
            var mutable = getter.Mutable || effects.MayWrite(use.Site);
            return new(mutable, mutable && (getter.ByRef || effects.MayWriteUnhanded(use.Site)), false);
        }

        private ChangedPlace Place(Expression target)
        {
            return new(target, holders.Reach(target), BodyHolders.ReturnsRef(target) ? [.. WriteEffects.Referents(target)] : []);
        }

        private static IEnumerable<Expression> ObjectReceivers(SourceUse use, FieldChanges fields, ImmutableArray<StoreChange> stores)
        {
            foreach(var store in stores)
            {
                if(!store.Recovery && SourcePlace.Of(store.Place.Target) is { Site: MemberAccessExpression or IndexExpression, Receiver: { } receiver })
                {
                    yield return receiver;
                }
            }

            if(fields.Mutable && use.Site is InvocationExpression { Receiver: MemberAccessExpression } or MemberAccessExpression or IndexExpression
                && use.Access.Place.Receiver is { } called)
            {
                yield return called;
            }
        }

        private LocalVariable? Owned(Expression? receiver)
        {
            return receiver is LocalReferenceExpression { Local: var local } && holders.OwnsStruct(local) ? local : null;
        }

        private ImmutableArray<LocalVariable> ImplicitReceivers(FlowStep step)
        {
            var calling = step switch
            {
                { Kind: FlowStepKind.Match or FlowStepKind.End, SelectionTarget: { } selection } => selection,
                { Kind: FlowStepKind.Run, Node: ForEachStatement or IsPatternExpression } => step.Node,
                { Kind: FlowStepKind.Evaluate or FlowStepKind.Assume } => step.Node,
                _ => null,
            };
            if(calling is null)
            {
                return [];
            }

            var calls = ImplicitReceiverCalls.Of(calling);
            if(countedIndexes.TryGetValue(calling, out var index))
            {
                calls = calls.Concat(ImplicitReceiverCalls.Of(index));
            }

            var locals = from call in calls
                         let local = Owned(ValueOperands.Unwrapped(call.Receiver))
                         where local is not null && !effects.KeepsReceiver(call.Member)
                         select local!;
            return [.. locals.Distinct()];
        }
    }
}