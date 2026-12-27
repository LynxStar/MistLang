using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerWrite(StepScope frame, Expression site)
    {
        if(site is CompoundAssignmentExpression compound)
        {
            if(compound.AmbiguousOperators.Count > 0 || (!BuiltIn(compound.Operator) && facts.Content.Operator(compound) is null))
            {
                throw new UnsupportedConstructException("operator: declared operator");
            }

            if(!ReferenceEquals(compound.Target, compound.TargetRead) || compound.GuardsRemainder)
            {
                throw new UnsupportedConstructException("compound assignment: guarded or re-read target");
            }
        }

        var actions = facts.Content.Stores(site).ToArray();
        if(actions.Length == 0)
        {
            throw new UnsupportedConstructException($"assignment: target {((AssignmentExpression)site).Target.GetType().Name}");
        }

        var plan = actions[0].Write;
        var input = plan.Operand!;
        WriteTarget? target = null;
        Operand? old = null;
        Operand? incoming = null;
        void lower(WritePhase phase)
        {
            switch(phase)
            {
                case WritePhase.Acquire:
                    target = Destination(frame, plan)
                        ?? throw new UnsupportedConstructException(plan.Exchange ? $"replace: location {plan.Destination.Source.GetType().Name}"
                            : $"assignment: target {plan.Destination.Source.GetType().Name}");
                    if(site is AssignmentExpression)
                    {
                        _ = Supported(target.Type, "assigned place");
                        if(plan.Condition == WriteCondition.Absent && ClassOf(target.Type) != TypeClass.Optional)
                        {
                            throw new UnsupportedConstructException($"assignment: coalescing into {Describe(target.Type)}");
                        }
                    }
                    else if(site is CompoundAssignmentExpression update)
                    {
                        CheckUpdate(update, target.Type);
                    }

                    break;

                case WritePhase.ReadOld:
                    old = Capture(target!.Read(plan.Exchange ? site : plan.OldRead));
                    break;

                case WritePhase.Incoming:
                    if(plan.Exchange)
                    {
                        var type = TypeOf(plan.Destination.Source);
                        _ = Supported(type, "replacement slot");
                        incoming = Capture(plan.InstallsDefault ? Default(frame, input, ProgramFacts.Default(type)) : Entering(frame, input, type));
                    }
                    else
                    {
                        incoming = plan.Kind == WriteKind.TakeDestination || site is CompoundAssignmentExpression ? Value(frame, input) : Hold(Entering(frame, input, target!.Type));
                    }

                    break;

                case WritePhase.Compute:
                    incoming = Compute((CompoundAssignmentExpression)site, target!.Type, old!, incoming!);
                    break;

                case WritePhase.Store:
                    if(plan.Kind == WriteKind.TakeDestination)
                    {
                        incoming = Converted(incoming!, incoming!.Type, target!.Type, input);
                    }

                    if(site is AssignmentExpression assignment && plan.Condition != WriteCondition.Absent && target!.Storage is { } storage)
                    {
                        Assign(frame, assignment, storage, incoming!);
                    }
                    else
                    {
                        if(target!.Access is not null)
                        {
                            incoming = Snapshot(incoming!);
                        }

                        Emit(target.Access is { } access
                            ? new Evaluate(site, InvokeMember(frame, access.Store(site, incoming!)))
                            : target.Store(site, incoming!));
                    }

                    break;

                default:
                    throw new InvalidOperationException($"Unexpected write phase {phase}.");
            }
        }

        foreach(var action in actions)
        {
            if(action.Condition == WriteCondition.Absent)
            {
                return FillAbsent(site, input, target!, old!, () =>
                {
                    foreach(var guarded in actions.Where(item => item.Condition == WriteCondition.Absent))
                    {
                        lower(guarded.Phase);
                    }

                    return incoming!;
                });
            }

            lower(action.Phase);
        }

        return new Copy(site, plan.Result == WriteResult.Old ? old! : incoming!);
    }

    private void CheckUpdate(CompoundAssignmentExpression compound, IMistType target)
    {
        if(TypeClasses.Unaliased(target) is EnumType { IsFlags: true } && Same(TypeOf(compound.Value), target)
            && compound.OperatorKind is BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr)
        {
            return;
        }

        if(facts.Content.Operator(compound) is { Member: Operator { IsSupplied: false } } run
            && run.Inputs.Length is 1 or 2 && run.Inputs.All(input => input.Mode == InputMode.Value && input.Copy is null)
            && Same(Close(compound.ResultType), target))
        {
            return;
        }

        if(!TypeClasses.IsPrimitive(target) || !TypeClasses.IsPrimitive(TypeOf(compound.Value)) || !Same(Close(compound.ResultType), target)
            || compound.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo
                or BinaryOperatorKind.BitwiseAnd or BinaryOperatorKind.BitwiseOr or BinaryOperatorKind.ExclusiveOr or BinaryOperatorKind.LeftShift or BinaryOperatorKind.RightShift))
        {
            throw new UnsupportedConstructException($"compound assignment: {compound.OperatorKind} over {Describe(target)}");
        }
    }

    private Operand Compute(CompoundAssignmentExpression compound, IMistType target, Operand before, Operand value)
    {
        if(facts.Content.Operator(compound) is { Member: Operator { IsSupplied: false } } run)
        {
            var arguments = run.Inputs.Select((input, index) =>
            {
                var operand = index == 0 ? before : value;
                var slot = input.Target ?? operand.Type;
                return new LoweredArgument(Converted(operand, operand.Type, slot, compound), ArgumentPassing.Value, input.Formal, slot);
            });
            return Hold(OperatorCall(compound, OperatorKey(run), [.. arguments], target, run));
        }

        var joins = TypeClasses.Is(target, ProgramModel.WellKnownTypes.String);
        if(joins)
        {
            value = Text(value, compound.Value, target);
        }
        else if(compound.ParameterTypes?.ElementAtOrDefault(1) is { } parameter)
        {
            value = Converted(value, TypeOf(compound.Value), Close(parameter), compound.Value);
        }

        return Hold(new BinaryOperation(compound, joins ? BinaryOperatorKind.Concatenate : compound.OperatorKind, before, value, target));
    }

    private Operation FillAbsent(Expression site, Expression input, WriteTarget target, Operand before, Func<Operand> fill)
    {
        var type = TypeOf(site);
        var after = Temporary(target.Type, site);
        var result = new LocalPlace(site, after);
        Emit(new Declare(site, after, null));
        var absent = Asked(site, TestKind.IsAbsent, before);
        var filled = Scope(input, () => Emit(new Store(site, result, fill())));
        Emit(new Branch(site, absent, filled, Scope(site, () => Emit(new Store(site, result, before)))));
        if(OptionalUnionIsUnit(type))
        {
            return new Copy(site, new Constant(site, null, type, ConstantKind.Unit));
        }

        return Same(TypeClasses.Payload(target.Type)!, type)
            ? new Convert(site, ConvertKind.Unwrap, new LocalValue(site, after), type)
            : new Copy(site, Converted(new LocalValue(site, after), target.Type, type, site));
    }
}