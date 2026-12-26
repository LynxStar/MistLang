using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed class Attempt(object origin, Operand function, IReadOnlyList<Operand> arguments, IMistType type) : Operation(origin, type)
{
    public Operand Function { get; } = function;

    public IReadOnlyList<Operand> Arguments { get; } = arguments;
}

internal sealed partial class BodyLowering
{
    private Attempt LowerAttempt(InvocationExpression invocation)
    {
        if(invocation.Arguments is not [var operation, ..] || TypeOf(operation) is not FunctionType type
            || type.ParameterTypes.Count != invocation.Arguments.Count - 1 || invocation.WrittenRef.Any(written => written))
        {
            throw new UnsupportedConstructException("catch without a fixed function signature");
        }

        var function = Snapshot(Value(operation));
        var arguments = new List<Operand>();
        foreach(var (index, slot) in type.ParameterTypes.Index())
        {
            var input = invocation.Arguments[index + 1];
            arguments.Add(Snapshot(Hold(Entering(input, Close(slot)))));
            MarkOwnership(input, atArgument: true);
        }

        return new Attempt(invocation, function, arguments, TypeOf(invocation));
    }

    private MakeFunction LowerReference(FunctionReferenceExpression reference)
    {
        var method = reference.Method;
        if(!method.Modifiers.IsStatic || reference.CatchAdapter is not null || reference.Captures.Count > 0
            || reference.TypeArguments.Count > 0 || TypeOf(reference) is not FunctionType signature
            || signature.ParameterTypes.Count != method.ParametersList.Count || !Same(signature.ReturnType, Close(method.ReturnType)))
        {
            throw new UnsupportedConstructException("function reference without a matching static signature");
        }

        var owner = CheckCallee(method, [], reference) ?? throw new UnsupportedConstructException("function reference without a declaring type");
        var target = new MethodKey(method, owner, []);
        var parameters = new List<LoweredLocal>();
        var passed = new List<LoweredArgument>();
        foreach(var (index, parameter) in method.ParametersList.Index())
        {
            var type = signature.ParameterTypes[index];
            if(!Same(type, Close(parameter.Type)) || parameter.Modifier.IsRef)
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