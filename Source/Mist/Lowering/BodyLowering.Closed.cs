using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

/// <summary>
/// The check that a lowered body is closed: no type on any of its nodes names a type parameter. It runs over the result
/// rather than trusting each place a type is read, so a read that forgot the type arguments refuses the body instead of
/// handing an open type to whoever prints it.
/// </summary>
internal sealed partial class BodyLowering
{
    private void CheckBody(LoweredBlock body)
    {
        CheckClosed(self?.Type);
        foreach(var local in locals.Values)
        {
            CheckClosed(local.Type);
        }

        CheckClosed(body);
    }

    private void CheckClosed(IMistType? type)
    {
        if(type is not null && (TypeParameterOccurrences.In(type).Count > 0 || TypeClasses.Unaliased(type) is MemberType { TypeParametersList.Count: > 0 }))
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
                CheckClosed(call.Receiver);
                CheckClosed(call.Holder);
                foreach(var argument in call.TypeArguments)
                {
                    CheckClosed(argument);
                }

                foreach(var argument in call.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case GetProperty get:
                CheckClosed(get.Receiver);
                CheckClosed(get.Holder);
                break;

            case Construct construct:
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
            case MemberPlace member:
                CheckClosed(member.Holder);
                break;

            case StaticPlace held:
                CheckClosed(held.Holder);
                break;

            case PayloadPlace payload:
                CheckClosed(payload.Optional);
                break;

            case ElementPlace element:
                CheckClosed(element.Holder);
                CheckClosed(element.Index);
                break;
        }
    }
}