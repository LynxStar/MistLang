using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Attempt LowerAttempt(InvocationExpression invocation, MemberRun plan)
    {
        if(plan.Kind != RunKind.Caught || plan.ReceiverExpression is not { } operation || TypeOf(operation) is not FunctionType type
            || type.ParameterTypes.Count != invocation.Arguments.Count - 1 || invocation.WrittenRef.Any(written => written))
        {
            throw new UnsupportedConstructException("catch without a fixed function signature");
        }

        Operand? function = null;
        var arguments = Inputs(plan, () => function = Snapshot(Value(plan.ReceiverExpression!)));
        return new Attempt(invocation, function!, [.. arguments.Select(argument => argument.Value)], TypeOf(invocation));
    }

    private MakeFunction LowerReference(FunctionReferenceExpression reference)
    {
        var activation = facts.Content.Of(reference).Activation!;
        var plan = activation.Invocation!;
        var method = (Method)plan.Member!;
        var types = plan.TypeArguments.Select(Close).ToList();
        if(!method.Modifiers.IsStatic || reference.CatchAdapter is not null || reference.Captures.Count > 0
            || (types.Count > 0 && plan.Context.Count == 0) || TypeOf(reference) is not FunctionType signature
            || signature.ParameterTypes.Count != method.ParametersList.Count || !Same(signature.ReturnType, Close(plan.Closing.Apply(method.ReturnType, null))))
        {
            throw new UnsupportedConstructException("function reference without a matching static signature");
        }

        var owner = CheckCallee(method, types, reference) ?? throw new UnsupportedConstructException("function reference without a declaring type");
        var target = new MethodKey(method, owner, [.. types]);
        if(target.Close(values: facts.Values).Parameters.Length != method.ParametersList.Count)
        {
            throw new UnsupportedConstructException("function reference with value parameters");
        }

        var parameters = new List<LoweredLocal>();
        var passed = new List<LoweredArgument>();
        foreach(var index in plan.Forwarded)
        {
            var input = plan.Inputs[index];
            var parameter = input.Formal!;
            var type = signature.ParameterTypes[index];
            if(!Same(type, Close(plan.Closing.Apply(parameter.Type, null))) || ProgramFacts.Transport(input.Mode) != ArgumentPassing.Value || parameter.IsFlattened)
            {
                throw new UnsupportedConstructException("function reference requiring argument adaptation");
            }

            var local = new LoweredLocal(parameter.Name, type, LoweredLocalKind.Parameter, parameter);
            parameters.Add(local);
            passed.Add(new LoweredArgument(new LocalValue(reference, local), ArgumentPassing.Value, parameter, type));
        }

        var result = signature.ReturnType;
        var function = Function(reference, parameters, result, () =>
        {
            var call = new Call(reference, target, null, passed, result);
            Emit(OptionalUnionIsUnit(result) ? new Evaluate(reference, call) : new Return(reference, Hold(call)));
        });
        return new MakeFunction(reference, function, signature);
    }
}