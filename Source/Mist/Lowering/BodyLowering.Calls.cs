using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private Operation LowerInvocation(InvocationExpression invocation)
    {
        if(invocation.Method is not { } callee)
        {
            return new Copy(invocation, Refused("call: function value", invocation.Type, invocation));
        }

        CheckCallee(callee);
        if(invocation.Captures.Count > 0 || invocation.EmptySpreads.Count > 0 || invocation.ReceiverPath.Count > 0
            || invocation.DefaultClosing is not null || invocation.CatchAdapter is not null)
        {
            Refuse("call: closing, spread or catch machinery");
        }

        if(TaskResult.Dropped(invocation) is not null || TaskResult.Awaits(invocation.Type) || callee.Modifiers.IsAsync)
        {
            Refuse("call: task or await");
        }

        var evaluated = new List<Evaluated>();
        var hasReceiver = false;
        switch(invocation.Receiver)
        {
            case MethodReferenceExpression { TypeArguments.Count: 0, DefaultClosing: null }:
                if(!callee.Modifiers.IsStatic)
                {
                    if(self is null)
                    {
                        Refuse("call: instance member without a receiver");
                    }
                    else
                    {
                        evaluated.Add(Mark(SelfHolder(invocation.Receiver)));
                        hasReceiver = true;
                    }
                }

                break;

            case MemberAccessExpression { IsConditional: false, TypeArguments.Count: 0, Captures.Count: 0, MovesReceiver: false } access:
                if(access.Receiver is TypeReferenceExpression)
                {
                    if(!callee.Modifiers.IsStatic)
                    {
                        Refuse("call: instance member named through a type");
                    }
                }
                else if(callee.Modifiers.IsStatic)
                {
                    Refuse("call: static member named through a value");
                }
                else
                {
                    evaluated.Add(Mark(Holder(access.Receiver)));
                    hasReceiver = true;
                }

                break;

            case MemberAccessExpression { IsConditional: true }:
                Refuse("call: conditional access");
                break;

            default:
                Refuse($"call: callee {invocation.Receiver.GetType().Name}");
                break;
        }

        if(LowerArguments(invocation.Arguments, callee.ParametersList, invocation.ParameterTypes, invocation.WrittenRef, evaluated) is null)
        {
            return new Copy(invocation, new Constant(invocation, null, invocation.Type));
        }

        var operands = Settle(evaluated);
        var receiver = hasReceiver ? operands[0] : null;
        if(receiver is not null)
        {
            Wrote(receiver);
        }

        return new Call(invocation, callee, receiver, Passed(operands, hasReceiver ? 1 : 0, callee.ParametersList), invocation.Type);
    }

    private void CheckCallee(Method callee)
    {
        if(callee.TypeParametersList.Count > 0 || callee.SourceDeclaration is not null)
        {
            Refuse("call: generic method");
        }
        else if(callee.DeclaringType is null)
        {
            Refuse("call: local function");
        }
        else if(Generic(callee.DeclaringType))
        {
            Refuse("call: member of a generic type");
        }
        else if(callee.DeclaringType is not (ClassType or StructType))
        {
            Refuse("call: member of an abstract");
        }

        if(callee.DeclaringBlock is not null || callee.ClosedBlock is not null || callee.ClrReceiver is not null)
        {
            Refuse("call: extension member");
        }

        if(callee.ContextBindingsList.Count > 0)
        {
            Refuse("call: context clause");
        }

        if(callee.Modifiers.IsRef || callee.Modifiers.ReturnsReadonlyRef || callee.ReturnedLoanParameter is not null)
        {
            Refuse("call: returns a reference or a loan");
        }
    }

    /// <summary>
    /// Evaluates arguments left to right, each converted to the type its position was bound against. Null when the
    /// argument list has a shape the spike does not lower.
    /// </summary>
    private List<Evaluated>? LowerArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound, IReadOnlyList<bool> writtenRef,
        List<Evaluated> evaluated)
    {
        if(arguments.Count != parameters.Count || arguments.Any(argument => argument is SpreadExpression) || parameters.Any(parameter => parameter.IsFlattened))
        {
            Refuse("call: spread, variadic or defaulted arguments");
            return null;
        }

        if(writtenRef.Any(written => written) || parameters.Any(parameter => parameter.Modifier.IsRef || parameter.Modifier.Direction != ByRefDirection.None))
        {
            Refuse("call: argument by reference");
            return null;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            var slot = bound?.ElementAtOrDefault(i) ?? parameters[i].Type;
            evaluated.Add(Mark(Hold(Entering(arguments[i], slot))));
        }

        return evaluated;
    }

    private static List<LoweredArgument> Passed(Operand[] operands, int from, IReadOnlyList<Parameter> parameters)
    {
        var passed = new List<LoweredArgument>();
        for(var i = from; i < operands.Length; i++)
        {
            passed.Add(new LoweredArgument(operands[i], ArgumentPassing.Value, parameters.ElementAtOrDefault(i - from)));
        }

        return passed;
    }

    private Operation LowerNew(NewExpression creation)
    {
        if(creation.Initializer.Count > 0)
        {
            Refuse("construction: initializer block");
        }

        if(creation.Captures.Count > 0 || creation.EmptySpreads.Count > 0 || creation.IsLeftToCSharp || creation.ContextTypes.Count > 0)
        {
            Refuse("construction: closing, spread or context machinery");
        }

        if(TypeClasses.Unaliased(creation.Type) is not (ClassType or StructType))
        {
            Refuse("construction: not a class or struct");
        }

        var evaluated = new List<Evaluated>();
        var parameters = creation.Constructor?.ParametersList ?? [];
        if(LowerArguments(creation.Arguments, parameters, creation.ParameterTypes, creation.WrittenRef, evaluated) is null)
        {
            return new Copy(creation, new Constant(creation, null, creation.Type));
        }

        return new Construct(creation, creation.Type, creation.Constructor, Passed(Settle(evaluated), 0, parameters));
    }
}