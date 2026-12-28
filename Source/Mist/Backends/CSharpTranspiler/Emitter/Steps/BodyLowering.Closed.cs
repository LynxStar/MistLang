using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private readonly OrderedDictionary<IMistType, SyntaxNode?> types = new();
    private readonly OrderedDictionary<MethodKey, SyntaxNode?> calls = new();
    private readonly ReachOrder<Field> fields = new();

    private void CheckBody(LoweredBlock body)
    {
        CheckClosed(Self?.Type);
        CheckClosed(Close(method.ReturnType));
        foreach(var local in locals.Values)
        {
            CheckClosed(local.Type, local.Origin);
        }

        CheckClosed(body);
    }

    private static SyntaxNode? Site(object? origin)
    {
        return origin switch
        {
            Expression expression => expression.Node,
            Field field => field.DeclarationNode,
            Parameter parameter => parameter.DeclarationNode,
            SyntaxNode node => node,
            _ => null,
        };
    }

    private void CheckClosed(IMistType? type, object? origin = null)
    {
        if(type is not null && types.TryAdd(type, Site(origin)) && TypeClasses.IsOpen(type))
        {
            Refuse("type: stays open after the type arguments are applied");
        }
    }

    private void CheckClosed(LoweredBlock block)
    {
        StepWalk.Visit(block, this, static (step, lowering, _) => lowering.CheckStep(step));
    }

    private void CheckStep(LoweredStatement statement)
    {
        switch(statement)
        {
            case DelegateConstruction chain:
                _ = calls.TryAdd(chain.Target, Site(chain.Origin));
                foreach(var argument in chain.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case Declare declare:
                CheckClosed(declare.Local.Type, declare.Origin);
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
                break;

            case Return returned:
                CheckClosed(returned.Value);
                break;

            case Release released:
                CheckClosed(released.Target);
                break;

            case Suspend wait:
                CheckClosed(wait.Work);
                CheckClosed(wait.Result?.Type);
                break;
        }
    }

    private void CheckClosed(Operation? operation)
    {
        CheckClosed(operation?.Type, operation?.Origin);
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
                _ = calls.TryAdd(call.Target, Site(call.Origin));
                CheckClosed(call.Receiver);
                CheckClosed(call.Target.Owner, call.Origin);
                foreach(var argument in call.Target.Arguments)
                {
                    if(argument is not (UnknownValueType or LiftedType))
                    {
                        CheckClosed(argument, call.Origin);
                    }
                }

                foreach(var argument in call.Arguments)
                {
                    CheckClosed(argument.Value);
                }

                break;

            case GetProperty get:
                _ = calls.TryAdd(get.Target, Site(get.Origin));
                CheckClosed(get.Receiver);
                CheckClosed(get.Target.Owner, get.Origin);
                break;

            case AllocateArray allocation:
                CheckClosed(allocation.Element, allocation.Origin);
                CheckClosed(allocation.Size);
                break;

            case RangeOffset offset:
                CheckClosed(offset.Range);
                CheckClosed(offset.Length);
                break;

            case ArrayLength length:
                CheckClosed(length.Array);
                break;

            case Construct construct:
                if(construct.Target is { } constructor)
                {
                    _ = calls.TryAdd(constructor, Site(construct.Origin));
                }
                else if(TypeClasses.IsView(construct.Type))
                {
                    var owner = (ClassType)TypeClasses.Declaration(construct.Type);
                    _ = calls.TryAdd(new MethodKey(facts.Values.Implicit(owner), construct.Type, []), Site(construct.Origin));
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
                if(clone.Target is { } target)
                {
                    _ = calls.TryAdd(target, Site(clone.Origin));
                }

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
                CheckClosed(test.Tested, test.Origin);
                break;
        }
    }

    private void CheckClosed(Operand? operand)
    {
        StepWalk.WalkParts(operand, (part, role) =>
        {
            CheckClosed(part.Type, part.Origin);
            switch(part)
            {
                case Constant { Kind: ConstantKind.TypeObject, Value: IMistType referent }:
                    CheckClosed(referent, part.Origin);
                    break;

                case MemberPlace { Field: { } field }:
                    _ = fields.Add(field);
                    break;

                case StaticPlace { Field: { } storage }:
                    _ = fields.Add(storage);
                    break;
            }
        }, part =>
        {
            if(part is StaticPlace storage)
            {
                CheckClosed(storage.Holder, storage.Origin);
            }
        });
    }
}