using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

internal sealed partial class BodyLowering
{
    private Operation LowerInvocation(InvocationExpression invocation, Operand? opened = null, IMistType? yields = null)
    {
        if(invocation.Method is not { } callee)
        {
            return new Copy(invocation, Refused("call: function value", TypeOf(invocation), invocation));
        }

        var typeArguments = (invocation.Receiver switch
        {
            MethodReferenceExpression reference => reference.TypeArguments,
            MemberAccessExpression named => named.TypeArguments,
            _ => [],
        }).Select(Close).ToList();
        var holder = CheckCallee(callee, typeArguments, invocation.Receiver);
        if(invocation.Captures.Count > 0 || invocation.EmptySpreads.Count > 0 || invocation.ReceiverPath.Count > 0
            || invocation.DefaultClosing is not null || invocation.CatchAdapter is not null)
        {
            Refuse("call: closing, spread or catch machinery");
        }

        if(TaskResult.Dropped(invocation) is not null || TaskResult.Awaits(TypeOf(invocation)) || callee.Modifiers.IsAsync)
        {
            Refuse("call: task or await");
        }

        var evaluated = new List<Evaluated>();
        var hasReceiver = false;
        switch(invocation.Receiver)
        {
            case MethodReferenceExpression { DefaultClosing: null }:
                if(!callee.Modifiers.IsStatic)
                {
                    MarkOwnership(invocation.Receiver);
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

            case MemberAccessExpression { Captures.Count: 0 } access when access.IsConditional == opened is not null:
                if(NamesType(access.Receiver))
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
                    evaluated.Add(Mark(opened ?? Holder(access.Receiver)));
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

        var result = yields ?? TypeOf(invocation);
        if(LowerArguments(invocation.Arguments, callee.ParametersList, invocation.ParameterTypes, invocation.WrittenRef, evaluated, Parameterized(callee)) is null)
        {
            return new Copy(invocation, new Constant(invocation, null, result));
        }

        var operands = Settle(evaluated);
        var receiver = hasReceiver ? operands[0] : null;
        if(receiver is not null)
        {
            if(gated.Remove(invocation, out var updates))
            {
                var present = Hold(new Test(invocation, TestKind.IsPresent, receiver, null, Truth));
                Emit(new Branch(invocation, present, Scope(invocation, () => updates.ForEach(Emit)), null));
            }

            Wrote(receiver);
        }

        return new Call(invocation, callee, receiver, Passed(operands, hasReceiver ? 1 : 0, callee.ParametersList, invocation.ParameterTypes), result)
        {
            Holder = holder,
            TypeArguments = typeArguments,
        };
    }

    private static bool Parameterized(Method callee)
    {
        return callee.TypeParametersList.Count > 0 || (callee.DeclaringType is { } declaring && Enclosing(declaring).Count > 0);
    }

    /// <summary>
    /// Checks what is called and answers the type a static member is called on, closed: the type the call names when
    /// that is the declaring type's own construction, and otherwise the declaring type as this body closes it.
    /// </summary>
    private IMistType? CheckCallee(Method callee, List<IMistType> typeArguments, Expression named)
    {
        IMistType? holder = null;
        if(callee.SourceDeclaration is not null)
        {
            Refuse("call: generic method");
        }
        else if(typeArguments.Count != callee.TypeParametersList.Count)
        {
            Refuse("call: generic method without its type arguments");
        }
        else if(typeArguments.Exists(argument => TypeParameterOccurrences.In(argument).Count > 0))
        {
            Refuse("call: generic method with an open type argument");
        }
        else if(typeArguments.Exists(TypeParameterOccurrences.BearsUnknown))
        {
            Refuse("call: generic method closed with unknown");
        }

        if(callee.DeclaringType is null)
        {
            Refuse("call: local function");
        }
        else if(callee.DeclaringType is not (ClassType or StructType))
        {
            Refuse(named is MemberAccessExpression { Receiver: var through } && TypeClasses.Unaliased(through.Type) is TypeParameter
                ? "call: member of a constraint through a type parameter, not resolved for the closed type"
                : "call: member of an abstract");
        }
        else if(callee.Modifiers.IsStatic)
        {
            holder = StaticHolder(callee.DeclaringType, named is MemberAccessExpression access ? access.Receiver : null, "call");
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

        return holder;
    }

    /// <summary>
    /// Evaluates arguments left to right, each converted to the type its position was bound against. Null when the
    /// argument list has a shape the spike does not lower.
    /// </summary>
    private List<Evaluated>? LowerArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound, IReadOnlyList<bool> writtenRef,
        List<Evaluated> evaluated, bool parameterized)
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

        if(parameterized && bound?.Count != arguments.Count)
        {
            Refuse("call: parameters of a generic without the types they were bound against");
            return null;
        }

        for(var i = 0; i < arguments.Count; i++)
        {
            var slot = Close(bound?.ElementAtOrDefault(i) ?? parameters[i].Type);
            var argument = Entering(arguments[i], slot);
            if(LendingConvention.ByLocation(parameters[i]) && ClassOf(slot) == TypeClass.Reference)
            {
                var loan = Capture(argument);
                evaluated.Add(Mark(new LocalPlace(arguments[i], loan.Local)));
            }
            else
            {
                evaluated.Add(Mark(Hold(argument)));
            }

            MarkOwnership(arguments[i], atArgument: true);
        }

        return evaluated;
    }

    private List<LoweredArgument> Passed(Operand[] operands, int from, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound)
    {
        var slots = (bound ?? []).Select(Close).ToList();
        var passed = new List<LoweredArgument>();
        for(var i = from; i < operands.Length; i++)
        {
            var passing = operands[i] is Place ? ArgumentPassing.Reference : ArgumentPassing.Value;
            passed.Add(new LoweredArgument(operands[i], passing, parameters.ElementAtOrDefault(i - from), slots.ElementAtOrDefault(i - from)));
        }

        return passed;
    }

    private Operation LowerNew(NewExpression creation)
    {
        if(creation.Initializer.Count > 0)
        {
            Refuse("construction: initializer block");
        }

        if(creation.Captures.Count > 0 || creation.EmptySpreads.Count > 0 || creation.ContextTypes.Count > 0)
        {
            Refuse("construction: closing, spread or context machinery");
        }

        var type = TypeOf(creation);
        if(TypeClasses.Unaliased(creation.Type) is TypeParameter)
        {
            Refuse("construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type");
        }
        else if(TypeClasses.Declaration(type) is not (ClassType or StructType))
        {
            Refuse("construction: not a class or struct");
        }

        var evaluated = new List<Evaluated>();
        var parameters = creation.Constructor?.ParametersList ?? [];
        if(LowerArguments(creation.Arguments, parameters, creation.ParameterTypes, creation.WrittenRef, evaluated, TypeClasses.Unaliased(type) is ConstructedType) is null)
        {
            return new Copy(creation, new Constant(creation, null, type));
        }

        return new Construct(creation, type, creation.Constructor, Passed(Settle(evaluated), 0, parameters, creation.ParameterTypes));
    }
}