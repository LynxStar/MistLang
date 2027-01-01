using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

internal enum OperandRole
{
    Value,
    Location,
    Holder,
}

internal readonly record struct OperandInput(Operand Value, OperandRole Role = OperandRole.Value, LoweredArgument? Argument = null)
{
    public static OperandInput Passed(LoweredArgument argument)
    {
        var use = argument.Passing == ArgumentPassing.Value ? OperandRole.Value : OperandRole.Location;
        return new OperandInput(argument.Value, use, argument);
    }
}

internal enum TargetTypes
{
    None,
    Owner,
    OwnerAndArguments,
}

internal readonly record struct TargetInput(MethodKey Key, Operand? Receiver, TargetTypes Discovered);

internal static class OperationInputs
{
    public static bool Visit(Operation operation, Action<OperandInput> operand,
        Action<TargetInput>? target = null, Action<IMistType>? type = null,
        Action<IMistType>? implicitConstruction = null, Action<LoweredFunction>? function = null)
    {
        void member(MethodKey key, Operand? receiver, TargetTypes discovered)
        {
            if(receiver is not null)
            {
                operand(new(receiver, OperandRole.Holder));
            }

            target?.Invoke(new(key, receiver, discovered));
        }

        void arguments(IReadOnlyList<LoweredArgument> passed)
        {
            foreach(var argument in passed)
            {
                operand(OperandInput.Passed(argument));
            }
        }

        switch(operation)
        {
            case StorageDefault:
                break;

            case Copy copy:
                operand(new(copy.Value));
                break;

            case Read read:
                operand(new(read.Place, OperandRole.Location));
                break;

            case UnaryOperation unary:
                operand(new(unary.Operand));
                break;

            case BinaryOperation binary:
                operand(new(binary.Left));
                operand(new(binary.Right));
                break;

            case Call call:
                member(call.Target, call.Receiver, TargetTypes.OwnerAndArguments);
                arguments(call.Arguments);
                break;

            case GetProperty get:
                member(get.Target, get.Receiver, TargetTypes.Owner);
                break;

            case Construct construct:
                if(construct.Target is { } constructor)
                {
                    target?.Invoke(new(constructor, null, TargetTypes.None));
                }
                else
                {
                    implicitConstruction?.Invoke(construct.Type);
                }

                arguments(construct.Arguments);
                break;

            case Clone clone:
                operand(new(clone.Value));
                if(clone.Target is { } copyTarget)
                {
                    target?.Invoke(new(copyTarget, clone.Value, TargetTypes.None));
                }

                break;

            case Attempt attempt:
                operand(new(attempt.Function));
                foreach(var argument in attempt.Arguments)
                {
                    operand(new(argument));
                }

                break;

            case Invoke invoke:
                operand(new(invoke.Function));
                arguments(invoke.Arguments);
                break;

            case Convert convert:
                operand(new(convert.Value));
                break;

            case Test test:
                operand(new(test.Value));
                if(test.Tested is { } tested)
                {
                    type?.Invoke(tested);
                }

                break;

            case AllocateArray allocation:
                type?.Invoke(allocation.Element);
                operand(new(allocation.Size));
                break;

            case RangeOffset offset:
                operand(new(offset.Range));
                operand(new(offset.Length));
                break;

            case ArrayLength length:
                operand(new(length.Array));
                break;

            default:
                if(StepWalk.FunctionOf(operation) is not { } nested)
                {
                    return false;
                }

                function?.Invoke(nested);
                break;
        }

        return true;
    }
}