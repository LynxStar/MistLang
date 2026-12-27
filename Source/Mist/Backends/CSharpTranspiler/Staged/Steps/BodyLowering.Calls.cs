using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerInvocation(InvocationExpression invocation, Operand? opened = null, IMistType? yields = null)
    {
        if(TaskResult.Dropped(invocation) is { } task)
        {
            return LowerWait(invocation, task);
        }

        if(invocation.CatchAdapter is { Awaits: false })
        {
            return LowerAttempt(invocation);
        }

        if(invocation.Method is not { } callee)
        {
            return LowerValueCall(invocation);
        }

        var written = invocation.Receiver switch
        {
            MethodReferenceExpression reference => reference.TypeArguments,
            MemberAccessExpression named => named.TypeArguments,
            _ => [],
        };
        var typeArguments = written.Select(Close).ToList();
        var holder = CheckCallee(callee, typeArguments, invocation.Receiver);
        if(invocation.EmptySpreads.Count > 0 || invocation.DefaultClosing is ConstructedType || invocation.CatchAdapter is not null)
        {
            Refuse("call: closing, spread or catch machinery");
        }

        var evaluated = new List<Operand>();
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
                        evaluated.Add(Snapshot(SelfHolder(invocation.Receiver)));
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
                    evaluated.Add(Snapshot(opened ?? Holder(access.Receiver)));
                    hasReceiver = true;
                }

                break;

            case MemberAccessExpression { IsConditional: true }:
                throw new UnsupportedConstructException("call: conditional access");

            default:
                throw new UnsupportedConstructException($"call: callee {invocation.Receiver.GetType().Name}");
        }

        var writer = hasReceiver && OnSelf(evaluated[0]) ? facts.Writer : null;
        var result = yields ?? TypeOf(invocation);
        var owner = TypeClasses.Unaliased(holder ?? evaluated[0].Type);
        var selected = new MethodKey(callee.DefaultDeclaration ?? callee, owner, [.. typeArguments.Select(TypeClasses.Unaliased)]);
        var target = MemberTable.Resolve(selected, writer);
        var extra = new List<LoweredArgument>();
        var read = ValueArguments(invocation, written, target, extra);
        LowerArguments(invocation.Arguments, callee.ParametersList, invocation.ParameterTypes, invocation.WrittenRef, evaluated, Parameterized(callee), read);

        var receiver = hasReceiver ? evaluated[0] : null;
        if(receiver is not null && gated.Remove(invocation, out var updates))
        {
            var present = Hold(new Test(invocation, TestKind.IsPresent, receiver, null, Truth));
            Emit(new Branch(invocation, present, Scope(invocation, () => updates.ForEach(Emit)), null));
        }

        var passed = Passed(evaluated, hasReceiver ? 1 : 0, callee.ParametersList, invocation.ParameterTypes);
        passed.AddRange(extra);
        return new Call(invocation, target, receiver, passed, result);
    }

    private bool OnSelf(Operand? receiver)
    {
        return (receiver is LocalPlace place && place.Local == self) || (receiver is LocalValue value && value.Local == self);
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
        else if(callee.DeclaringType is AbstractType && named is MemberAccessExpression accessThrough
            && TypeClasses.Unaliased(accessThrough.Receiver.Type) is TypeParameter)
        {
            throw new UnsupportedConstructException("call: member of a constraint through a type parameter");
        }
        else if(callee is { DeclaringType: AbstractType, Modifiers.IsStatic: true })
        {
            throw new UnsupportedConstructException("call: static member of an abstract");
        }
        else if(callee.Modifiers.IsStatic)
        {
            holder = StaticHolder(callee.DeclaringType, named is MemberAccessExpression access ? access.Receiver : null, "call");
        }

        if(callee.ReceiverBlock is not null || callee.ClosedBlock is not null)
        {
            Refuse("call: extension member");
        }

        if(callee.ContextBindingsList.Count > 0)
        {
            Refuse("call: context clause");
        }

        if(callee.Modifiers.ReturnsReadonlyRef || (callee.ReturnedLoanParameter is not null && !callee.Modifiers.IsRef))
        {
            Refuse("call: returns a reference or a loan");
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

        if(duties.ChainHandsOn() && chain.ChainArgumentsList.Any(argument => argument is not (LocalReferenceExpression or LiteralExpression)))
        {
            throw new UnsupportedConstructException("release: a parameter handed on by a constructor chain that also computes an argument");
        }

        var evaluated = new List<Operand>();
        LowerArguments(chain.ChainArgumentsList, target.ParametersList, chain.ChainParameterTypes, chain.ChainWrittenRef, evaluated, false);
        var arguments = Passed(evaluated, 0, target.ParametersList, chain.ChainParameterTypes);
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
        List<Operand> evaluated, bool parameterized, Action<int, Operand>? read = null)
    {
        if(arguments.Count != parameters.Count || arguments.Any(argument => argument is SpreadExpression) || parameters.Any(parameter => parameter.IsFlattened))
        {
            throw new UnsupportedConstructException("call: spread, variadic or defaulted arguments");
        }

        if(parameters.Any(parameter => parameter.Modifier.Direction == ByRefDirection.Out))
        {
            Refuse("call: output argument");
        }

        if(parameterized && arguments.Count > 0 && bound?.Count != arguments.Count)
        {
            throw new UnsupportedConstructException("call: parameters of a generic without the types they were bound against");
        }

        var inputs = new List<CallInput>(arguments.Count);
        for(var i = 0; i < arguments.Count; i++)
        {
            var slot = Close(bound?.ElementAtOrDefault(i) ?? parameters[i].Type);
            var byReference = Passing(parameters[i]) != ArgumentPassing.Value || writtenRef.ElementAtOrDefault(i);
            inputs.Add(ReadInput(arguments[i], slot, byReference, !byReference && Passing(parameters[i], slot) != ArgumentPassing.Value));
            read?.Invoke(i, inputs[^1].Value);
        }

        foreach(var input in inputs)
        {
            evaluated.Add(Transfer(input));
        }
    }

    private readonly record struct CallInput(Operand Value, CloneExpression? Copy);

    private CallInput ReadInput(Expression argument, IMistType slot, bool byReference = false, bool lent = false)
    {
        if(byReference)
        {
            var location = PlaceOf(argument) ?? throw new UnsupportedConstructException("reference argument without a place");
            MarkOwnership(argument, atArgument: true);
            return new CallInput(Snapshot(location), null);
        }

        var copy = argument as CloneExpression;
        if(lent && copy is null && Same(TypeOf(argument), slot) && PlaceOf(argument) is { } storage)
        {
            MarkOwnership(argument, atArgument: true);
            return new CallInput(Snapshot(storage), null);
        }

        var operation = Entering(copy?.Source ?? argument, slot);
        var value = lent && copy is null ? new LocalPlace(argument, Capture(operation).Local) : Snapshot(Hold(operation));
        if(copy is null)
        {
            MarkOwnership(argument, atArgument: true);
        }

        return new CallInput(value, copy);
    }

    private Operand Transfer(CallInput input)
    {
        if(input.Copy is not { } copy)
        {
            return input.Value;
        }

        if(input.Value is Place || copy.CopiesOwnedFields || copy.IsLifted || !Same(input.Value.Type, TypeOf(copy)) || !TypeClasses.FlatCopy(input.Value.Type))
        {
            throw new UnsupportedConstructException("copy into an owned parameter with nontrivial storage");
        }

        var value = Hold(AfterEvaluation(copy, new Clone(copy, input.Value)));
        MarkOwnership(copy, atArgument: true);
        return value;
    }

    private List<Operand> FunctionInputs(IEnumerable<Expression> arguments, FunctionType function)
    {
        var inputs = arguments.Select((argument, index) => ReadInput(argument, Close(function.ParameterTypes[index]))).ToList();
        return [.. inputs.Select(Transfer)];
    }

    private static ArgumentPassing Passing(Parameter parameter)
    {
        return parameter.Modifier switch
        {
            { Direction: ByRefDirection.In } or { IsRef: true, IsReadonly: true } => ArgumentPassing.ReadonlyReference,
            { IsRef: true } or { Direction: ByRefDirection.Ref } => ArgumentPassing.Reference,
            _ => ArgumentPassing.Value,
        };
    }

    private ArgumentPassing Passing(Parameter parameter, IMistType closed)
    {
        var passing = Passings.Of(parameter, closed);
        return passing == Passing(parameter) || ClassOf(closed) == TypeClass.Value ? passing
            : throw new UnsupportedConstructException("parameter: an optional or a union of an owned struct lent as its lender's storage");
    }

    private List<LoweredArgument> Passed(List<Operand> operands, int from, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound)
    {
        var slots = (bound ?? []).Select(Close).ToList();
        var passed = new List<LoweredArgument>();
        for(var i = from; i < operands.Count; i++)
        {
            var parameter = parameters[i - from];
            var passing = Passing(parameter);
            if(operands[i] is Place && passing == ArgumentPassing.Value)
            {
                passing = ArgumentPassing.Reference;
            }

            passed.Add(new LoweredArgument(operands[i], passing, parameter, slots.ElementAtOrDefault(i - from)));
        }

        return passed;
    }

    private Operation LowerNew(NewExpression creation)
    {
        if(creation.Initializer.Count > 0)
        {
            Refuse("construction: initializer block");
        }

        var type = TypeOf(creation);
        if(ValueClosings.Fields(type).Any())
        {
            if(creation.Constructor is not null || creation.Arguments.Count != 0 || creation.ContextTypes.Count != 0)
            {
                throw new UnsupportedConstructException($"dependent constructor on {type.Name}");
            }

            return InitializeSlots(creation, new Construct(creation, type, null, []));
        }

        if(creation.Captures.Count > 0 || creation.EmptySpreads.Count > 0 || creation.ContextTypes.Count > 0)
        {
            Refuse("construction: closing, spread or context machinery");
        }

        if(TypeClasses.Unaliased(creation.Type) is TypeParameter)
        {
            throw new UnsupportedConstructException("construction: of a type parameter, whose constructor was chosen for the constraint and not for the closed type");
        }
        else if(TypeClasses.Declaration(type) is not (ClassType or StructType))
        {
            throw new UnsupportedConstructException("construction: not a class or struct");
        }

        var evaluated = new List<Operand>();
        var parameters = creation.Constructor?.ParametersList ?? [];
        LowerArguments(creation.Arguments, parameters, creation.ParameterTypes, creation.WrittenRef, evaluated, TypeClasses.Unaliased(type) is ConstructedType);

        return new Construct(creation, type, creation.Constructor, Passed(evaluated, 0, parameters, creation.ParameterTypes));
    }
}