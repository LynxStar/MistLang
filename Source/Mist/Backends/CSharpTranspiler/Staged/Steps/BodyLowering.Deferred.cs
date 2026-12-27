using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private IMistType delivered;

    private LoweredFunction Function(object origin, IReadOnlyList<LoweredLocal> parameters, IMistType result, Action fill)
    {
        var (enclosingBound, enclosingResult) = (bound, delivered);
        bound = [];
        delivered = result;
        try
        {
            var block = Scope(origin, fill);
            for(var i = 0; i < bound.Count; i++)
            {
                block.Statements.Insert(i, new Declare(bound[i].Origin, bound[i], null));
            }

            return new LoweredFunction(origin, parameters, block, result, ProgramFacts.Captured(block, parameters));
        }
        finally
        {
            bound = enclosingBound;
            delivered = enclosingResult;
        }
    }

    private Operation LowerGroup(FunctionReferenceExpression group)
    {
        var activation = facts.Content.Of(group).Activation!;
        var plan = activation.Invocation!;
        var method = (Method)plan.Member!;
        var block = method.IsSupplied || ProgramFacts.ExtensionReceiver(method) is null ? null : method.DeclaringBlock;
        if(TypeOf(group) is not FunctionType type || activation.Receiver is not { } receiver || method.Modifiers.IsStatic
            || group.Captures.Count != 0 || group.CatchAdapter is not null || (group.TypeArguments.Count != 0 && block is null)
            || ClassOf(TypeOf(receiver)) != TypeClass.Reference || method.ParametersList.Count != type.ParameterTypes.Count
            || plan.Inputs.Any(input => ProgramFacts.Transport(input.Mode) != ArgumentPassing.Value)
            || method.Modifiers.IsRef || method.Modifiers.IsAsync || group.ContextTypes.Count != 0)
        {
            throw new UnsupportedConstructException($"method group {method.Name}");
        }

        MethodKey target;
        LocalValue held;
        if(block is not null)
        {
            var carrier = facts.Values.Carriers.Close(block, plan.Closing);
            target = new MethodKey(method.SourceDeclaration ?? method, carrier, [.. plan.TypeArguments.Select(Close)]);
            held = Capture(Entering(receiver, target.Close(values: facts.Values).Parameters[0]));
        }
        else
        {
            _ = CheckCallee(method, [], group);
            held = Capture(Lower(receiver));
            target = ProgramFacts.Resolve(new MethodKey(method, TypeClasses.Unaliased(held.Type), []), null);
        }

        var parameters = type.ParameterTypes.Select((part, index) =>
            new LoweredLocal($"arg{index}", part, LoweredLocalKind.Parameter, group)).ToArray();
        var function = Function(group, parameters, type.ReturnType, () =>
        {
            var arguments = plan.Forwarded.Select(index =>
                new LoweredArgument(new LocalValue(group, parameters[index]), ArgumentPassing.Value, plan.Inputs[index].Formal, parameters[index].Type)).ToArray();
            var call = block is null ? new Call(group, target, held, arguments, type.ReturnType)
                : new Call(group, target, null, [new LoweredArgument(held, ArgumentPassing.Value, null), .. arguments], type.ReturnType);
            if(OptionalUnionIsUnit(type.ReturnType))
            {
                Emit(new Evaluate(group, call));
            }
            else
            {
                Emit(new Return(group, Hold(call)));
            }
        });
        return new MakeFunction(group, function, type);
    }

    private Operation LowerLambda(LambdaExpression lambda)
    {
        if(TypeOf(lambda) is not FunctionType type || lambda.IsAsync || lambda.UnionCarrierDelegateType is not null)
        {
            throw new UnsupportedConstructException("function value: declared async or carried as a union");
        }

        var parameters = new List<LoweredLocal>();
        foreach(var parameter in lambda.Parameters)
        {
            if(parameter.IsRef)
            {
                throw new UnsupportedConstructException("function value: parameter by reference");
            }

            var local = new LoweredLocal(parameter.Name, Close(parameter.Type), LoweredLocalKind.Parameter, parameter);
            _ = Supported(local.Type, "parameter");
            locals[parameter] = local;
            parameters.Add(local);
        }

        var activation = facts.Content.Of(lambda).Activation!;
        var result = Close(type.ReturnType);
        var function = Function(lambda, parameters, result, () =>
        {
            if(activation.Body is Block body)
            {
                LowerStatements(body.Statements);
            }
            else if(activation.Body is Expression value)
            {
                Yield(lambda, value, result);
            }
        });
        return new MakeFunction(lambda, function, type);
    }

    private void Yield(object origin, Expression value, IMistType result)
    {
        if(OptionalUnionIsUnit(result))
        {
            WithLoans(value, PrepareLoans(value), () => Discard(value));
            return;
        }

        Reserve(PrepareLoans(value));
        Emit(new Return(origin, Hold(Entering(value, result))));
    }

    private Operation LowerAsync(AsyncExpression started)
    {
        var activation = facts.Content.Of(started).Activation!;
        var operand = (Expression)activation.Body!;
        if(activation.Kind != ActivationKind.Start)
        {
            return Lower(operand);
        }

        var result = TypeOf(operand);
        var work = Function(started, [], result, () => Yield(started, operand, result));
        return new Start(started, work, TypeOf(started));
    }

    private Operation LowerWait(InvocationExpression wait, Expression task)
    {
        if(wait.Receiver is MemberAccessExpression { IsConditional: true })
        {
            throw new UnsupportedConstructException("wait: for a task that may be absent");
        }

        var held = Value(task);
        var type = TypeOf(wait);
        if(OptionalUnionIsUnit(type))
        {
            Emit(new Suspend(wait, new Copy(wait, held), null));
            return new Copy(wait, new Constant(wait, null, type, ConstantKind.Unit));
        }

        _ = Supported(type, "awaited value");
        var result = Temporary(type, wait);
        Emit(new Suspend(wait, new Copy(wait, held), result));
        return new Copy(wait, new LocalValue(wait, result));
    }

    private Operation LowerValueCall(InvocationExpression invocation, MemberRun plan)
    {
        if(TypeClasses.Unaliased(TypeOf(invocation.Receiver)) is not FunctionType function || invocation.Arguments.Count != function.ParameterTypes.Count)
        {
            throw new UnsupportedConstructException("call: through a value that is not a function");
        }

        if(invocation.Captures.Count > 0 || invocation.EmptySpreads.Count > 0 || invocation.CatchAdapter is not null
            || invocation.WrittenRef.Any(written => written) || invocation.Arguments.Any(argument => argument is SpreadExpression))
        {
            throw new UnsupportedConstructException("call: closing, spread, reference or catch machinery through a function value");
        }

        Operand? receiver = null;
        var passed = Inputs(plan, () => receiver = Snapshot(Value(plan.ReceiverExpression!)));
        return new Invoke(invocation, receiver!, passed, TypeOf(invocation));
    }
}