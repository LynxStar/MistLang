using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation Association(StepScope frame, InvocationExpression invocation, MemberRun plan)
    {
        var arguments = Inputs(frame, plan, null);
        var key = arguments[0].Value;
        var result = TypeOf(invocation);
        var field = facts.Values.ExceptionSlot(key.Type, arguments.Count == 1 ? TypeClasses.Payload(result) ?? result : arguments[1].Value.Type);
        var place = new MemberPlace(invocation, key, field, arguments.Count == 1 ? result : field.Type);
        if(arguments.Count == 1)
        {
            return new Read(invocation, place);
        }

        Emit(new Store(invocation, place, arguments[1].Value));
        return new Copy(invocation, new Constant(invocation, null, result, ConstantKind.Unit));
    }

    private Attempt LowerAttempt(StepScope frame, InvocationExpression invocation, MemberRun plan)
    {
        if(plan.Kind != RunKind.Caught || plan.ReceiverExpression is not { } operation || ProgramFacts.Function(TypeOf(operation)) is not { } type
            || type.ParameterTypes.Count != plan.Forwarded.Count() || invocation.WrittenRef.Any(written => written))
        {
            throw new UnsupportedConstructException("catch without a fixed function signature");
        }

        Operand? function = null;
        var arguments = Inputs(frame, plan, () => function = Snapshot(Value(frame, plan.ReceiverExpression!)));
        return new Attempt(invocation, function!, [.. arguments.Select(argument => argument.Value)], TypeOf(invocation))
        {
            Awaits = invocation.CatchAdapter!.Awaits,
        };
    }

    private MakeFunction LowerReference(StepScope frame, FunctionReferenceExpression reference)
    {
        var activation = facts.Content.Of(reference).Activation!;
        var plan = activation.Invocation!;
        var method = (Method)plan.Member!;
        if(reference.CatchAdapter is not null
            || ProgramFacts.Function(TypeOf(reference)) is not { } signature || signature.ParameterTypes.Count != plan.Inputs.Length)
        {
            throw new UnsupportedConstructException("function reference without a matching static signature");
        }

        if(IsLocalFunction(method))
        {
            var name = FunctionTarget(reference, method);
            var shape = ProgramFacts.Function(name.Type)!;
            return forward(shape.ParameterTypes, passed => new Invoke(reference, name, passed, shape.ReturnType));
        }

        var types = plan.TypeArguments.Select(Close).ToList();
        var owner = CheckCallee(method, types, reference.Receiver ?? reference)
            ?? throw new UnsupportedConstructException("function reference without a declaring type");
        var target = new MethodKey(method, owner, [.. types]);
        var closed = target.Close(values: facts.Values);
        var extra = new List<LoweredArgument>();
        var save = ValueArguments(frame, reference, plan.TypeArguments, method, types, extra);
        foreach(var action in activation.Creation)
        {
            if(action.Capture is { } capture)
            {
                save?.Invoke(capture, null);
            }
        }

        if(closed.Parameters.Length != method.ParametersList.Count + extra.Count)
        {
            throw new UnsupportedConstructException("function reference requiring dependent argument adaptation");
        }

        return forward(closed.Parameters, passed =>
        {
            passed.AddRange(extra);
            return new Call(reference, target, null, passed, closed.Result);
        });

        MakeFunction forward(IReadOnlyList<IMistType> slots, Func<List<LoweredArgument>, Operation> invoke)
        {
            var pack = facts.Content.Pack(plan);
            var parameters = new List<LoweredLocal>();
            var passed = new List<LoweredArgument>();
            foreach(var index in plan.Forwarded)
            {
                var input = plan.Inputs[index];
                var parameter = input.Formal!;
                var type = signature.ParameterTypes[index];
                if((!parameter.IsFlattened && !Same(type, slots[input.Ordinal])) || ProgramFacts.Transport(input.Mode) != ArgumentPassing.Value)
                {
                    throw new UnsupportedConstructException("function reference requiring argument adaptation");
                }

                var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter);
                parameters.Add(local);
                passed.Add(new LoweredArgument(new LocalValue(reference, local), ArgumentPassing.Value, parameter, type));
            }

            var result = signature.ReturnType;
            var function = Function(frame, reference, parameters, result, _ =>
            {
                if(pack is { Whole: false } && !method.IsSupplied)
                {
                    CollectPack(plan, pack, passed);
                }

                var call = invoke(passed);
                Emit(OptionalUnionIsUnit(result) ? new Evaluate(reference, call)
                    : new Return(reference, Converted(Hold(call), call.Type, result, reference)));
            });
            return new MakeFunction(reference, function, TypeOf(reference));
        }
    }
}