using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private readonly ReachOrder<IMistType> types = new();
    private readonly ReachOrder<MethodKey> calls = new();
    private readonly ReachOrder<Field> fields = new();

    private void CheckBody(LoweredBlock body)
    {
        CheckClosed(Self?.Type);
        CheckClosed(Close(method.ReturnType));
        foreach(var local in locals.Values)
        {
            CheckClosed(local.Type);
        }

        CheckClosed(body);
    }

    private void CheckClosed(IMistType? type)
    {
        if(type is not null && types.Add(type) && (TypeParameterOccurrences.In(type).Count > 0 || TypeClasses.Unaliased(type) is MemberType { TypeParametersList.Count: > 0 }))
        {
            Refuse("type: stays open after the type arguments are applied");
        }
    }

    private void CheckClosed(LoweredStatement? statement)
    {
        switch(statement)
        {
            case LoweredBlock block:
                block.Statements.ForEach(CheckClosed);
                break;

            case DelegateConstruction chain:
                _ = calls.Add(chain.Target);
                foreach(var argument in chain.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case Declare declare:
                CheckClosed(declare.Local.Type);
                CheckClosed(declare.Initial);
                break;

            case Store store:
                CheckClosed(store.Target);
                CheckClosed(store.Value);
                break;

            case Evaluate evaluate:
                CheckClosed(evaluate.Operation);
                break;

            case Branch branch:
                CheckClosed(branch.Condition);
                CheckClosed(branch.Then);
                CheckClosed(branch.Otherwise);
                break;

            case Loop loop:
                CheckClosed(loop.Body);
                break;

            case Return returned:
                CheckClosed(returned.Value);
                break;

            case Release released:
                CheckClosed(released.Target);
                CheckClosed(released.Action);
                break;

            case Suspend wait:
                CheckClosed(wait.Work);
                CheckClosed(wait.Result?.Type);
                break;

            case OnExit held:
                CheckClosed(held.During);
                CheckClosed(held.Cleanup);
                break;
        }
    }

    private void CheckClosed(Operation? operation)
    {
        CheckClosed(operation?.Type);
        switch(operation)
        {
            case Copy copy:
                CheckClosed(copy.Value);
                break;

            case Read read:
                CheckClosed(read.Place);
                break;

            case UnaryOperation unary:
                CheckClosed(unary.Operand);
                break;

            case BinaryOperation binary:
                CheckClosed(binary.Left);
                CheckClosed(binary.Right);
                break;

            case Call call:
                _ = calls.Add(call.Target);
                CheckClosed(call.Receiver);
                CheckClosed(call.Target.Owner);
                foreach(var argument in call.Target.Arguments)
                {
                    if(argument is not (UnknownValueType or LiftedType))
                    {
                        CheckClosed(argument);
                    }
                }

                foreach(var argument in call.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case GetProperty get:
                _ = calls.Add(get.Target);
                CheckClosed(get.Receiver);
                CheckClosed(get.Target.Owner);
                break;

            case AllocateArray allocation:
                CheckClosed(allocation.Element);
                CheckClosed(allocation.Size);
                break;

            case ArrayLength length:
                CheckClosed(length.Array);
                break;

            case Construct construct:
                if(construct.Target is { } constructor)
                {
                    _ = calls.Add(constructor);
                }

                foreach(var argument in construct.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case Convert convert:
                CheckClosed(convert.Value);
                break;

            case Clone clone:
                CheckClosed(clone.Value);
                break;

            case Attempt attempt:
                CheckClosed(attempt.Function);
                foreach(var argument in attempt.Arguments)
                {
                    CheckClosed(argument);
                }

                break;

            case Invoke invoke:
                CheckClosed(invoke.Function);
                foreach(var argument in invoke.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case MakeFunction or Start when StepWalk.FunctionOf(operation) is { } function:
                CheckClosed(function.Result);
                foreach(var parameter in function.Parameters)
                {
                    CheckClosed(parameter.Type);
                }

                CheckClosed(function.Block);
                break;

            case Test test:
                CheckClosed(test.Value);
                CheckClosed(test.Tested);
                break;
        }
    }

    private void CheckClosed(Operand? operand)
    {
        CheckClosed(operand?.Type);
        switch(operand)
        {
            case Constant { Kind: ConstantKind.TypeObject, Value: IMistType referent }:
                CheckClosed(referent);
                break;

            case MemberPlace member:
                if(member.Field is { } field)
                {
                    _ = fields.Add(field);
                }

                CheckClosed(member.Holder);
                break;

            case StaticPlace held:
                if(held.Field is { } storage)
                {
                    _ = fields.Add(storage);
                }

                foreach(var key in held.Keys)
                {
                    CheckClosed(key);
                }

                CheckClosed(held.Holder);
                break;

            case PayloadPlace payload:
                CheckClosed(payload.Optional);
                break;

            case ElementPlace element:
                CheckClosed(element.Holder);
                CheckClosed(element.Index);
                break;

            case ChosenPlace chosen:
                CheckClosed(chosen.Choice);
                foreach(var place in chosen.Places)
                {
                    CheckClosed(place);
                }

                break;
        }
    }
}