using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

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
        if(operation is null)
        {
            return;
        }

        var origin = operation.Origin;
        CheckClosed(operation.Type, origin);
        _ = OperationInputs.Visit(operation, input => CheckClosed(input.Value),
            target => Discover(target, origin), type => CheckClosed(type, origin),
            type => DiscoverImplicit(type, origin), CheckClosed);
    }

    private void Discover(TargetInput target, object? origin)
    {
        _ = calls.TryAdd(target.Key, Site(origin));
        if(target.Discovered is TargetTypes.Owner or TargetTypes.OwnerAndArguments)
        {
            CheckClosed(target.Key.Owner, origin);
        }

        if(target.Discovered == TargetTypes.OwnerAndArguments)
        {
            foreach(var argument in target.Key.Arguments)
            {
                if(argument is not (UnknownValueType or LiftedType))
                {
                    CheckClosed(argument, origin);
                }
            }
        }
    }

    private void DiscoverImplicit(IMistType type, object? origin)
    {
        if(TypeClasses.IsView(type))
        {
            var owner = (ClassType)TypeClasses.Declaration(type);
            _ = calls.TryAdd(new MethodKey(facts.Values.Implicit(owner), type, []), Site(origin));
        }
    }

    private void CheckClosed(LoweredFunction function)
    {
        CheckClosed(function.Result);
        foreach(var parameter in function.Parameters)
        {
            CheckClosed(parameter.Type);
        }

        CheckClosed(function.Block);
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