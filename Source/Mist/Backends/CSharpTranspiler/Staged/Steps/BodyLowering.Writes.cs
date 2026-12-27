using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerWrite(Expression site)
    {
        if(site is CompoundAssignmentExpression compound)
        {
            if(!BuiltIn(compound.Operator) || compound.AmbiguousOperators.Count > 0)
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

        var plan = actions[0].Store;
        var input = plan.Input!;
        Place? target = null;
        Operand? old = null;
        Operand? incoming = null;
        void lower(StorePhase phase)
        {
            switch(phase)
            {
                case StorePhase.Acquire:
                    target = Acquire(plan.Target, retain: true, backing: plan.Backing)
                        ?? throw new UnsupportedConstructException(plan.Exchange ? $"replace: location {plan.Target.Source.GetType().Name}"
                            : $"assignment: target {plan.Target.Source.GetType().Name}");
                    if(site is AssignmentExpression)
                    {
                        _ = Supported(target.Type, "assigned place");
                        if(plan.Absent && ClassOf(target.Type) != TypeClass.Optional)
                        {
                            throw new UnsupportedConstructException($"assignment: coalescing into {Describe(target.Type)}");
                        }
                    }
                    else if(site is CompoundAssignmentExpression update)
                    {
                        CheckUpdate(update, target.Type);
                    }

                    break;

                case StorePhase.ReadOld:
                    old = Capture(new Read(plan.Exchange ? site : plan.Old, target!));
                    break;

                case StorePhase.Incoming:
                    if(plan.Exchange)
                    {
                        var type = TypeOf(plan.Target.Source);
                        _ = Supported(type, "replacement slot");
                        incoming = Capture(plan.Default ? new StorageDefault(input, type) : Entering(input, type));
                    }
                    else
                    {
                        incoming = plan.Taken || site is CompoundAssignmentExpression ? Value(input) : Hold(Entering(input, target!.Type));
                    }

                    break;

                case StorePhase.Compute:
                    incoming = Compute((CompoundAssignmentExpression)site, target!.Type, old!, incoming!);
                    break;

                case StorePhase.Store:
                    if(plan.Taken)
                    {
                        incoming = Converted(incoming!, incoming!.Type, target!.Type, input);
                    }

                    if(site is AssignmentExpression assignment && !plan.Absent)
                    {
                        Assign(assignment, target!, incoming!);
                    }
                    else
                    {
                        Emit(new Store(site, target!, incoming!));
                    }

                    break;

                default:
                    throw new InvalidOperationException($"Unexpected write phase {phase}.");
            }
        }

        foreach(var action in actions)
        {
            if(action.Guarded)
            {
                return FillAbsent(site, input, target!, old!, () =>
                {
                    foreach(var guarded in actions.Where(item => item.Guarded))
                    {
                        lower(guarded.Phase);
                    }

                    return incoming!;
                });
            }

            lower(action.Phase);
        }

        return new Copy(site, plan.YieldsOld ? old! : incoming!);
    }

    private void CheckUpdate(CompoundAssignmentExpression compound, IMistType target)
    {
        if(!TypeClasses.IsPrimitive(target) || !TypeClasses.IsPrimitive(TypeOf(compound.Value)) || !Same(Close(compound.ResultType), target)
            || compound.OperatorKind is not (BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply))
        {
            throw new UnsupportedConstructException($"compound assignment: {compound.OperatorKind} over {Describe(target)}");
        }
    }

    private Operand Compute(CompoundAssignmentExpression compound, IMistType target, Operand before, Operand value)
    {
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

    private Operation FillAbsent(Expression site, Expression input, Place target, Operand before, Func<Operand> fill)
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