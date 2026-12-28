using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    private readonly Dictionary<ReplaceExpression, FlowPlace> receiving = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Expression, FlowWrite> updates = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<WriteAction> Actions(Expression expression)
    {
        if(expression is CompoundAssignmentExpression or AssignmentExpression { IsCoalescing: true })
        {
            foreach(var action in new FlowStep(FlowStepKind.Run, expression).Content(this).Order)
            {
                yield return action;
            }
        }

        foreach(var action in new FlowStep(FlowStepKind.Evaluate, expression).Content(this).Order)
        {
            yield return action;
        }
    }

    public bool IsDestination(object parent, Expression child)
    {
        if(parent is not (AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression or SwapExpression or RefRebindStatement))
        {
            return false;
        }

        var step = new FlowStep(FlowStepKind.Evaluate, parent);
        return step.Content(this).Writes.Any(write => write.Kind != WriteKind.Argument && ReferenceEquals(write.Destination.Site, child));
    }

    private void IndexTake(FlowStep step)
    {
        switch(step)
        {
            case { Kind: FlowStepKind.Evaluate, Node: AssignmentExpression assignment } when SourceWrite.TakeOf(assignment) is { } take:
                receiving[take] = PlaceOf(assignment.Target);
                break;
            case { Kind: FlowStepKind.Declare, Node: LocalDeclarationStatement { Initializer: { } value } local }
                when SourceWrite.Unconverted(value) is ReplaceExpression { IsTake: true } take:
                receiving[take] = LocalSlot(local, local.Local);
                break;
        }
    }

    private StepContent WithStorage(FlowStep step, StepContent description)
    {
        var place = step switch
        {
            { Kind: FlowStepKind.Evaluate, Node: Expression expression } => PlaceOf(expression),
            { Kind: FlowStepKind.Select, Node: SwitchArm arm } => PlaceOf(arm.Result),
            { Kind: FlowStepKind.Declare or FlowStepKind.Introduce or FlowStepKind.Bind, Variable: { } variable } => LocalSlot(step.Node, variable),
            _ => null,
        };
        var effects = description.Runs.Where(run => run.Kind != RunKind.Deferred)
            .SelectMany(run => run.Inputs).Where(input => input.Location is not null)
            .Select(input => Passed(step.Node, input));
        var writes = DirectWrites(step, place);
        return description with
        {
            Place = place,
            ProjectionPath = step.Kind is FlowStepKind.Run or FlowStepKind.Bind ? step.Node switch
            {
                PropertySubpattern sub => subjects.GetValueOrDefault(sub.Pattern),
                ListPatternElement { Subpattern: { } sub } => subjects.GetValueOrDefault(sub),
                TupleElement tuple => subjects.GetValueOrDefault(tuple.Tuple.Elements[tuple.Index]),
                Pattern pattern => subjects.GetValueOrDefault(pattern),
                _ => null,
            } : null,
            Writes = [.. effects, .. writes],
            Order = [.. WriteOrder(step, writes)],
        };
    }

    private BoundInput Located(BoundInput input)
    {
        if(input.Source is not { } actual || input.Mode is not (InputMode.Readonly or InputMode.Output or InputMode.Writable or InputMode.Lent))
        {
            return input;
        }

        var source = input.Formal is { } formal && SlotBorrowArguments.IsSlotBorrow(formal) ? SlotBorrowArguments.Location(actual) : actual;
        var location = PlaceOf(source);
        if(input.Mode == InputMode.Lent && input.Target is { } target)
        {
            var parts = LentParts(input.Formal, target);
            var lender = source is ImplicitConversionExpression { Operator: null } conversion ? PlaceOf(conversion.Operand) : location;
            if(lender.HasStorage && parts.Any(part => Assignability.Identical(lender.Type, part)))
            {
                return input with { Location = lender };
            }
        }

        if(input.Mode == InputMode.Lent && (input.Target is null || !Assignability.Identical(location.Type, input.Target) || !location.HasStorage))
        {
            location = location with { Access = Acquisition.Copy };
        }

        return input with { Location = location };
    }

    private static FlowWrite Passed(object site, BoundInput input)
    {
        var condition = input.Mode switch
        {
            InputMode.Output => WriteCondition.NormalReturn,
            InputMode.Readonly => WriteCondition.ReadOnly,
            _ => WriteCondition.MayWrite,
        };
        return new(site, WriteKind.Argument, input.Location!) { Input = input, Condition = condition };
    }

    private ImmutableArray<FlowWrite> DirectWrites(FlowStep step, FlowPlace? place)
    {
        var node = step.Node;
        switch(step.Kind)
        {
            case FlowStepKind.Declare when SourceBinding.Of(node) is { } binding:
                return [BindingWrite(node, binding, place!)];

            case FlowStepKind.Introduce when node is TupleDeconstructionStatement tuple:
                var index = tuple.Targets.Index().First(pair => pair.Item == step.Variable).Index;
                return [new(node, WriteKind.Initialize, place!, tuple.Initializer)
                {
                    SourcePath = new SubjectPath(tuple.Initializer, index),
                    Conversion = tuple.ElementConversions[index],
                }];

            case FlowStepKind.Introduce when node is ForEachStatement loop:
                return [new(node, WriteKind.Initialize, place!)
                {
                    SourcePath = new SubjectPath(loop.Collection, (object?)loop.Current ?? loop),
                    Condition = WriteCondition.Iteration,
                    Conversion = loop.ElementConversion,
                }];

            case FlowStepKind.Run when node is WithBlockStatement { Binding: null } scope:
                var type = Close(scope.KeyType);
                return [new(node, WriteKind.Initialize, PlaceConstruction.Create(node, new(RootKind.Context, scope, type), type, Acquisition.Direct), scope.Value)];

            case FlowStepKind.Introduce when node is WithBlockStatement scope:
                return [new(node, WriteKind.Initialize, place!, scope.Value)];

            case FlowStepKind.Introduce when node is LambdaExpression or LocalFunctionStatement:
                return [new(node, WriteKind.Initialize, place!) { SourcePath = (object?)step.Variable?.Parameter ?? step.Variable }];

            case FlowStepKind.Bind when node is Pattern:
                return [new(node, WriteKind.Initialize, place!, step.BindingSource)
                {
                    SourcePath = subjects.GetValueOrDefault(node) ?? step.BindingSource,
                    Condition = WriteCondition.Match,
                }];

            case FlowStepKind.Evaluate:
                return EvaluatedWrites(node);
            default:
                return [];
        }
    }

    private ImmutableArray<FlowWrite> EvaluatedWrites(object node)
    {
        switch(node)
        {
            case AssignmentExpression { Target: TupleLiteralExpression } assignment:
                return [.. Deconstructions.Stores(assignment).Select(pair => new FlowWrite(node, WriteKind.Assign, PlaceOf(pair.Target), pair.Value)
                {
                    Condition = WriteCondition.Recovery,
                    SourcePath = assignment.Value,
                })];

            case AssignmentExpression assignment:
                return [Update(assignment)];

            case CompoundAssignmentExpression compound:
                return [Update(compound)];

            case SwapExpression or ReplaceExpression:
                return [.. SourceWrite.Exchanges(node).Select(CloseWrite)];

            case RefRebindStatement rebind when SourceBinding.Of(node) is { } binding:
                return [BindingWrite(node, binding, LocalSlot(rebind.Target, binding.Local))];

            case ReturnStatement when SourceBinding.Exposure(node) is { } value:
                return [new(node, WriteKind.Expose, PlaceOf(value))];

            case ArrayLiteralExpression array:
                return [.. array.Elements.Select((element, position) => new FlowWrite(node, WriteKind.Initialize,
                    PlaceOf(array).Project(new(HopKind.Element, array, Close(array.ElementType), Position: position), Acquisition.Direct), element))];

            case ObjectInitializerAssignment { IsTargetFailed: false, Add: null } entry:
                var member = entry.Member switch
                {
                    FieldResult field => (object)field.Field,
                    PropertyResult property => property.Property,
                    _ => null,
                };
                var type = Close(entry.TargetType ?? entry.Value.Type);
                var root = owners.GetValueOrDefault(entry) is not NewExpression receiver ? PlaceConstruction.Create(entry, new(RootKind.Fresh, entry, type), type, Acquisition.Copy) : PlaceOf(receiver);
                var access = member is Property ? Acquisition.Accessor : Acquisition.Direct;
                var hop = new PlaceHop(member is Property ? HopKind.Accessor : HopKind.Field, entry, type, member);
                return [new(node, WriteKind.Initialize, root.Project(hop, access), entry.Value)];

            default:
                return [];
        }
    }

    private FlowWrite BindingWrite(object site, SourceBinding binding, FlowPlace destination)
    {
        return new(site, binding.Kind, destination, binding.Source)
        {
            Referent = binding.BindsReference ? PlaceOf(binding.Source) : null,
            Peer = binding.Peer is { } peer ? PlaceOf(peer) : null,
        };
    }

    private FlowWrite Update(Expression expression)
    {
        if(updates.TryGetValue(expression, out var update))
        {
            return update;
        }

        update = CloseWrite(SourceWrite.Update(expression)!.Value);
        updates.Add(expression, update);
        return update;
    }

    private FlowWrite CloseWrite(SourceWrite write)
    {
        var destination = PlaceOf(write.Storage);
        var condition = write.Exchange ? WriteCondition.Reached : Guard(destination);
        return new(write.Site, write.Kind, destination, write.Value)
        {
            Peer = write.Site is ReplaceExpression replace ? receiving.GetValueOrDefault(replace) : write.Peer is { } peer ? PlaceOf(peer) : null,
            OldRead = write.Coalescing ? write.Storage : write.OldRead,
            Condition = write.Coalescing ? WriteCondition.Absent : condition,
            Result = write.Result,
        };
    }

    private static WriteCondition Guard(FlowPlace destination)
    {
        return destination.Hops.Any(hop => hop.Conditional) ? WriteCondition.Present : WriteCondition.Reached;
    }

    private IEnumerable<WriteAction> WriteOrder(FlowStep step, ImmutableArray<FlowWrite> writes)
    {
        if(step is { Kind: FlowStepKind.Run, Node: CompoundAssignmentExpression or AssignmentExpression { IsCoalescing: true } })
        {
            var early = Update((Expression)step.Node);
            yield return new(WritePhase.Acquire, early, Guard(early.Destination));
            yield return new(WritePhase.ReadOld, early, Guard(early.Destination));
            yield break;
        }

        if(writes is [{ Kind: WriteKind.Swap } left, var right])
        {
            yield return new(WritePhase.Acquire, left);
            yield return new(WritePhase.Acquire, right);
            yield return new(WritePhase.ReadOld, left);
            yield return new(WritePhase.ReadOld, right);
            yield return new(WritePhase.Store, left);
            yield return new(WritePhase.Store, right);
            yield return new(WritePhase.TransferState, left);
            yield break;
        }

        foreach(var write in writes)
        {
            if(write.Condition == WriteCondition.Recovery)
            {
                continue;
            }

            if(write.Kind == WriteKind.Assign)
            {
                yield return new(WritePhase.Acquire, write, write.Condition);
            }

            yield return new(WritePhase.Incoming, write, write.Condition);
            if(write.Kind == WriteKind.Compound)
            {
                yield return new(WritePhase.Compute, write, write.Condition);
            }

            if(write.Kind is WriteKind.Replace or WriteKind.TakeSource or WriteKind.TakeDestination && step.Kind == FlowStepKind.Evaluate)
            {
                yield return new(WritePhase.Acquire, write, write.Condition);
                if(write.OldRead is not null)
                {
                    yield return new(WritePhase.ReadOld, write);
                }
            }

            if(write.Kind != WriteKind.Expose)
            {
                yield return new(WritePhase.Store, write, write.Condition);
            }
        }
    }
}