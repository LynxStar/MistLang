using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private LoweredFunction Function(StepScope frame, object origin, IReadOnlyList<LoweredLocal> parameters, IMistType result, Action<StepScope> fill)
    {
        var block = Scope(origin, () => WithBindings(frame with { Result = result, Entry = false }, fill));
        return new LoweredFunction(origin, parameters, block, result, ProgramFacts.Captured(block, parameters));
    }

    private Operation LowerGroup(StepScope frame, FunctionReferenceExpression group)
    {
        var activation = facts.Content.Of(group).Activation!;
        var plan = activation.Invocation!;
        var method = (Method)plan.Member!;
        var block = method.IsSupplied || ProgramFacts.ExtensionReceiver(method) is null ? null : method.DeclaringBlock;
        var receiver = activation.Receiver;
        if(TypeOf(group) is not FunctionType type || method.Modifiers.IsStatic
            || (receiver is null && (activation.Capture.Kind != ReceiverKind.Self || Self is null || block is not null))
            || group.Captures.Count != 0 || group.CatchAdapter is not null || (group.TypeArguments.Count != 0 && block is null)
            || ClassOf(receiver is null ? Self!.Type : TypeOf(receiver)) is not (TypeClass.Reference or TypeClass.Value or TypeClass.Primitive) || method.ParametersList.Count != type.ParameterTypes.Count
            || plan.Inputs.Any(input => ProgramFacts.Transport(input.Mode) != ArgumentPassing.Value)
            || method.Modifiers.IsRef)
        {
            throw new UnsupportedConstructException($"method group {method.Name}");
        }

        MethodKey target;
        LocalValue held;
        if(block is not null)
        {
            var carrier = facts.Values.Carriers.Close(block, plan.Closing);
            target = new MethodKey(method.SourceDeclaration ?? method, carrier, [.. plan.TypeArguments.Select(Close)]);
            held = Capture(Entering(frame, receiver!, target.Close(values: facts.Values).Parameters[0]));
        }
        else
        {
            _ = CheckCallee(method, [], receiver);
            held = Capture(receiver is null ? new Copy(group, new LocalValue(group, Self!)) : Lower(frame, receiver));
            target = ProgramFacts.Resolve(new MethodKey(method, TypeClasses.Unaliased(held.Type), []), null);
        }

        var parameters = type.ParameterTypes.Select((part, index) =>
            new LoweredLocal($"arg{index}", part, LoweredLocalKind.Parameter, group)).ToArray();
        var function = Function(frame, group, parameters, type.ReturnType, nested =>
        {
            var arguments = plan.Forwarded.Select(index =>
                new LoweredArgument(new LocalValue(group, parameters[index]), ArgumentPassing.Value, plan.Inputs[index].Formal, parameters[index].Type)).ToArray();
            var call = block is null ? new Call(group, target, held, arguments, type.ReturnType)
                : new Call(group, target, null, [new LoweredArgument(held, ArgumentPassing.Value, null), .. arguments], type.ReturnType);
            var run = InvokeMember(nested, call);
            if(OptionalUnionIsUnit(type.ReturnType))
            {
                Emit(new Evaluate(group, run));
            }
            else
            {
                Emit(new Return(group, Hold(run)));
            }
        });
        return new MakeFunction(group, function, type);
    }

    private Operation LowerLambda(StepScope frame, LambdaExpression lambda)
    {
        if(ProgramFacts.Function(TypeOf(lambda)) is not { } type)
        {
            throw new UnsupportedConstructException("function value without a function type");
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
        if(lambda.IsAsync)
        {
            result = TypeClasses.Awaited(result) ?? throw new UnsupportedConstructException("async function without a task result");
        }

        var function = Function(frame with { FreshElement = false }, lambda, parameters, result, nested =>
        {
            if(frame.FreshElement && parameters.Count > 0)
            {
                ProtectInput(nested, lambda, new LocalValue(lambda, parameters[0]));
            }

            if(activation.Body is Block body)
            {
                LowerStatements(nested, body.Statements);
            }
            else if(activation.Body is Expression value)
            {
                Yield(nested, lambda, value);
            }
        });
        return new MakeFunction(lambda, function, TypeOf(lambda)) { Quoted = frame.Quoted };
    }

    private void Yield(StepScope frame, object origin, Expression value)
    {
        var result = frame.Result;
        if(OptionalUnionIsUnit(result))
        {
            WithLoans(frame, value, PrepareLoans(frame, value), () => Discard(frame, value));
            return;
        }

        Reserve(frame, PrepareLoans(frame, value));
        Emit(new Return(origin, Hold(Entering(frame, value, result))));
    }

    private Start LowerAsync(StepScope frame, AsyncBlockExpression started)
    {
        var body = (Block)facts.Content.Of(started).Activation!.Body!;
        var task = TypeOf(started);
        var result = TypeClasses.Awaited(task) ?? throw new UnsupportedConstructException("async block without a task result");
        var work = Function(frame, started, [], result, nested => LowerStatements(nested, body.Statements));
        return new Start(started, work, task);
    }

    private Operation LowerAsync(StepScope frame, AsyncExpression started)
    {
        var activation = facts.Content.Of(started).Activation!;
        var operand = (Expression)activation.Body!;
        if(activation.Kind != ActivationKind.Start)
        {
            return Lower(frame, operand);
        }

        var result = TypeOf(operand);
        var work = Function(frame, started, [], result, nested => Yield(nested, started, operand));
        return new Start(started, work, TypeOf(started));
    }

    private Operation LowerWait(StepScope frame, InvocationExpression wait, Expression task)
    {
        if(wait.Receiver is MemberAccessExpression { IsConditional: true })
        {
            throw new UnsupportedConstructException("wait: for a task that may be absent");
        }

        var held = Value(frame, task);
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

    private void ProtectInput(StepScope frame, object site, Operand value)
    {
        var source = new ReleasedInput(site);
        var saved = Capture(new Copy(source, value));
        HoldUntilExit(frame, source, source, new LocalPlace(source, saved.Local), false, true);
    }

    private Operation LowerValueCall(StepScope frame, InvocationExpression invocation, MemberRun plan)
    {
        if(ProgramFacts.Function(TypeClasses.Unaliased(TypeOf(invocation.Receiver))) is not { } function || plan.Forwarded.Count() != function.ParameterTypes.Count)
        {
            throw new UnsupportedConstructException("call: through a value that is not a function");
        }

        if(invocation.Captures.Count > 0 || invocation.CatchAdapter is not null
            || invocation.WrittenRef.Any(written => written))
        {
            throw new UnsupportedConstructException("call: closing, spread, reference or catch machinery through a function value");
        }

        Operand? receiver = null;
        var passed = Inputs(frame, plan, () => receiver = Snapshot(Value(frame, plan.ReceiverExpression!)));
        var call = new Invoke(invocation, receiver!, passed, TypeOf(invocation));
        var fresh = duties.FreshInputs(plan).ToArray();
        if(fresh.Length == 0)
        {
            return call;
        }

        var result = OptionalUnionIsUnit(call.Type) ? null : Temporary(call.Type, invocation);
        if(result is not null)
        {
            Emit(new Declare(invocation, result, null));
        }

        Emit(Scope(invocation, () =>
        {
            foreach(var index in fresh)
            {
                ProtectInput(frame, invocation, passed[index].Value);
            }

            Emit(result is null ? new Evaluate(invocation, call) : new Store(invocation, new LocalPlace(invocation, result), Hold(call)));
        }));
        return new Copy(invocation, result is null ? new Constant(invocation, null, call.Type, ConstantKind.Unit) : new LocalValue(invocation, result));
    }
}