using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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
            throw new UnsupportedConstructException("call: function value");
        }

        var typeArguments = (invocation.Receiver switch
        {
            MethodReferenceExpression reference => reference.TypeArguments,
            MemberAccessExpression named => named.TypeArguments,
            _ => [],
        }).Select(Close).ToList();
        var holder = CheckCallee(callee, typeArguments, invocation.Receiver);
        if(invocation.Captures.Count > 0 || invocation.EmptySpreads.Count > 0
            || invocation.DefaultClosing is ConstructedType || invocation.CatchAdapter is not null)
        {
            throw new UnsupportedConstructException("call: closing, spread or catch machinery");
        }

        if(TaskResult.Dropped(invocation) is not null || TaskResult.Awaits(TypeOf(invocation)) || callee.Modifiers.IsAsync)
        {
            throw new UnsupportedConstructException("call: task or await");
        }

        var evaluated = new List<Evaluated>();
        var hasReceiver = false;
        switch(invocation.Receiver)
        {
            case MethodReferenceExpression:
                if(!callee.Modifiers.IsStatic)
                {
                    MarkOwnership(invocation.Receiver);
                    if(self is null)
                    {
                        throw new UnsupportedConstructException("call: instance member without a receiver");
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
                        throw new UnsupportedConstructException("call: instance member named through a type");
                    }
                }
                else if(callee.Modifiers.IsStatic)
                {
                    throw new UnsupportedConstructException("call: static member named through a value");
                }
                else
                {
                    evaluated.Add(Mark(opened ?? Holder(access.Receiver)));
                    hasReceiver = true;
                }

                break;

            case MemberAccessExpression { IsConditional: true }:
                throw new UnsupportedConstructException("call: conditional access");

            default:
                throw new UnsupportedConstructException($"call: callee {invocation.Receiver.GetType().Name}");
        }

        var result = yields ?? TypeOf(invocation);
        LowerArguments(invocation.Arguments, callee.ParametersList, invocation.ParameterTypes, invocation.WrittenRef, evaluated, Parameterized(callee));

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

        var owner = TypeClasses.Unaliased(holder ?? receiver!.Type);
        var selected = callee.DefaultDeclaration ?? callee;
        var target = OnSelf(receiver) && facts.Writer is { } writer
            ? writer.Resolve(selected, owner, [.. typeArguments.Select(TypeClasses.Unaliased)])
            : new MethodKey(selected, owner, [.. typeArguments.Select(TypeClasses.Unaliased)]);
        return new Call(invocation, target, receiver, Passed(operands, hasReceiver ? 1 : 0, callee.ParametersList, invocation.ParameterTypes), result);
    }

    private bool OnSelf(Operand? receiver)
    {
        return receiver is LocalPlace place && place.Local == self || receiver is LocalValue value && value.Local == self;
    }

    private static bool Parameterized(Method callee)
    {
        return callee.TypeParametersList.Count > 0 || (callee.DeclaringType is { } declaring && Enclosing(declaring).Count > 0);
    }

    private IMistType? CheckCallee(Method callee, List<IMistType> typeArguments, Expression named)
    {
        IMistType? holder = null;
        if(callee.SourceDeclaration is not null)
        {
            throw new UnsupportedConstructException("call: generic method");
        }
        else if(typeArguments.Count != callee.TypeParametersList.Count)
        {
            throw new UnsupportedConstructException("call: generic method without its type arguments");
        }
        else if(typeArguments.Exists(argument => TypeParameterOccurrences.In(argument).Count > 0))
        {
            throw new UnsupportedConstructException("call: generic method with an open type argument");
        }
        else if(typeArguments.Exists(TypeParameterOccurrences.BearsUnknown))
        {
            throw new UnsupportedConstructException("call: generic method closed with unknown");
        }

        if(callee.DeclaringType is null)
        {
            throw new UnsupportedConstructException("call: local function");
        }
        else if(callee.DeclaringType is AbstractType && (callee.Modifiers.IsStatic || named is MemberAccessExpression { Receiver.Type: TypeParameter }))
        {
            throw new UnsupportedConstructException(named is MemberAccessExpression { Receiver: var through } && TypeClasses.Unaliased(through.Type) is TypeParameter
                ? "call: member of a constraint through a type parameter, not resolved for the closed type"
                : "call: member of an abstract");
        }
        else if(callee.Modifiers.IsStatic)
        {
            holder = StaticHolder(callee.DeclaringType, named is MemberAccessExpression access ? access.Receiver : null, "call");
        }

        if(callee.ReceiverBlock is not null || callee.ClosedBlock is not null)
        {
            throw new UnsupportedConstructException("call: extension member");
        }

        if(callee.ContextBindingsList.Count > 0)
        {
            throw new UnsupportedConstructException("call: context clause");
        }

        if(callee.Modifiers.IsRef || callee.Modifiers.ReturnsReadonlyRef || callee.ReturnedLoanParameter is not null)
        {
            throw new UnsupportedConstructException("call: returns a reference or a loan");
        }

        return holder;
    }

    private void LowerChain()
    {
        if(method is not Constructor { ChainKind: not ConstructorChainKind.None } chain)
        {
            return;
        }

        if(chain.ChainedConstructor is not { } target)
        {
            throw new UnsupportedConstructException("unresolved constructor delegation");
        }

        var evaluated = new List<Evaluated>();
        LowerArguments(chain.ChainArgumentsList, target.ParametersList, chain.ChainParameterTypes, chain.ChainWrittenRef, evaluated, false);
        var arguments = Passed(Settle(evaluated), 0, target.ParametersList, chain.ChainParameterTypes);
        if(chain.ChainKind == ConstructorChainKind.This)
        {
            Emit(new DelegateConstruction(new MethodKey(target, self!.Type, []), arguments));
            return;
        }

        var parent = facts.Writer?.Base ?? throw new UnsupportedConstructException("base constructor without a layout");
        var source = Hold(new Construct(chain, parent.Owner, target, arguments));
        foreach(var field in parent.Fields.Where(field => !field.Declaration.Modifiers.IsStatic))
        {
            var value = Hold(new Read(chain, new MemberPlace(chain, source, field.Declaration, field.Type)));
            Emit(new Store(chain, new MemberPlace(chain, SelfHolder(chain), field.Declaration, field.Type), value));
        }
    }

    private void LowerArguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound, IReadOnlyList<bool> writtenRef,
        List<Evaluated> evaluated, bool parameterized)
    {
        if(arguments.Count != parameters.Count || arguments.Any(argument => argument is SpreadExpression) || parameters.Any(parameter => parameter.IsFlattened))
        {
            throw new UnsupportedConstructException("call: spread, variadic or defaulted arguments");
        }

        if(writtenRef.Any(written => written) || parameters.Any(parameter => parameter.Modifier.IsRef || parameter.Modifier.Direction != ByRefDirection.None))
        {
            throw new UnsupportedConstructException("call: argument by reference");
        }

        if(parameterized && arguments.Count > 0 && bound?.Count != arguments.Count)
        {
            throw new UnsupportedConstructException("call: parameters of a generic without the types they were bound against");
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
            throw new UnsupportedConstructException("construction: initializer block");
        }

        if(creation.Captures.Count > 0 || creation.EmptySpreads.Count > 0 || creation.ContextTypes.Count > 0)
        {
            throw new UnsupportedConstructException("construction: closing, spread or context machinery");
        }

        var type = TypeOf(creation);
        if(TypeClasses.Unaliased(creation.Type) is TypeParameter)
        {
            throw new UnsupportedConstructException("construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type");
        }
        else if(TypeClasses.Declaration(type) is not (ClassType or StructType))
        {
            throw new UnsupportedConstructException("construction: not a class or struct");
        }

        var evaluated = new List<Evaluated>();
        var parameters = creation.Constructor?.ParametersList ?? [];
        LowerArguments(creation.Arguments, parameters, creation.ParameterTypes, creation.WrittenRef, evaluated, TypeClasses.Unaliased(type) is ConstructedType);

        return new Construct(creation, type, creation.Constructor, Passed(Settle(evaluated), 0, parameters, creation.ParameterTypes));
    }
}