using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerInvocation(InvocationExpression invocation, Operand? opened = null, IMistType? yields = null)
    {
        var plan = facts.Content.Call(invocation);
        if(plan.RelocationLength is { } length)
        {
            return Relocate(invocation, plan, length);
        }

        if(plan.Kind == RunKind.Wait)
        {
            return LowerWait(invocation, plan.ReceiverExpression!);
        }

        if(invocation.CatchAdapter is { Awaits: false })
        {
            return LowerAttempt(invocation, plan);
        }

        if(plan.Kind == RunKind.Indirect)
        {
            return LowerValueCall(invocation, plan);
        }

        if((plan.Member ?? invocation.Method) is not Method callee)
        {
            throw new UnsupportedConstructException("call: closing, spread or catch machinery");
        }

        if(callee is { ClrReceiver: not null, SequenceLengthOperation: SequenceLengthOperation.Preserved, Name: "AsSpan" }
            && plan is { ReceiverExpression: { } source, Inputs.Length: 0, Conditional: false }
            && TypeClasses.SpanElement(TypeOf(invocation)) is not null)
        {
            return new Convert(invocation, ConvertKind.AsSpan, Value(source), TypeOf(invocation));
        }

        if(invocation.CatchAdapter is null && callee is { ClrReceiver.IsRef: false, ReceiverBlock: { } projected }
            && (projected.TypeParametersList.Count > 0 || callee.TypeParametersList.Count > 0))
        {
            return SuppliedExtension(invocation, plan, callee.SourceDeclaration ?? callee, projected, opened, yields);
        }

        if(invocation.CatchAdapter is null && !callee.IsSupplied && callee.DeclaringBlock is { Receiver: not null } extension)
        {
            return ExtensionCall(invocation, plan, callee.SourceDeclaration ?? callee, extension, opened, yields);
        }

        var typeArguments = plan.TypeArguments.Select(Close).ToList();
        var holder = CheckCallee(callee, typeArguments, invocation.Receiver);
        if(invocation.EmptySpreads.Count > 0 || invocation.CatchAdapter is not null)
        {
            Refuse("call: closing, spread or catch machinery");
        }

        if(invocation.Receiver is MemberAccessExpression access)
        {
            if(access.Captures.Count > 0 || access.IsConditional != (opened is not null))
            {
                throw new UnsupportedConstructException(access.IsConditional ? "call: conditional access" : "call: callee MemberAccessExpression");
            }

            if(NamesType(access.Receiver) != callee.Modifiers.IsStatic)
            {
                throw new UnsupportedConstructException(callee.Modifiers.IsStatic
                    ? "call: static member named through a value" : "call: instance member named through a type");
            }
        }
        else if(invocation.Receiver is not MethodReferenceExpression)
        {
            throw new UnsupportedConstructException($"call: callee {invocation.Receiver.GetType().Name}");
        }

        Operand? receiver = null;
        void receive()
        {
            if(plan.Receiver.Kind == ReceiverKind.Self)
            {
                MarkOwnership(invocation.Receiver);
                if(self is null)
                {
                    throw new UnsupportedConstructException("call: instance member without a receiver");
                }

                receiver = Snapshot(SelfHolder(invocation.Receiver));
            }
            else
            {
                receiver = opened is null ? Holder(plan.ReceiverExpression!, retain: true) : Snapshot(opened);
            }
        }

        var result = yields ?? TypeOf(invocation);
        var extra = new List<LoweredArgument>();
        var passed = LowerArguments(plan, callee.ParametersList, invocation.ParameterTypes, Parameterized(callee), receive,
            () => ValueArguments(invocation, plan.TypeArguments, callee, typeArguments, extra));
        var owner = TypeClasses.Unaliased(holder ?? receiver!.Type);
        var selected = new MethodKey(callee.DefaultDeclaration ?? callee, owner, [.. typeArguments.Select(TypeClasses.Unaliased)]);
        if(selected.Declaration.DeclaringType is AbstractType contract)
        {
            var closing = ProgramFacts.SelectedClosing(contract, invocation, callee, plan, facts.Closing);
            selected = selected with { Contract = closing is null ? null : Close(closing) as ConstructedType };
        }

        var target = ProgramFacts.Invocation(selected, plan, OnSelf(receiver) ? facts.Writer : null);
        if(receiver is not null && gated.Remove(invocation, out var updates))
        {
            var present = Hold(new Test(invocation, TestKind.IsPresent, receiver, null, Truth));
            Emit(new Branch(invocation, present, Scope(invocation, () => updates.ForEach(Emit)), null));
        }

        passed.AddRange(extra);
        if(holder is not null && !callee.IsSupplied)
        {
            passed.AddRange(ClosingArguments(invocation, holder, WrittenOwner((invocation.Receiver as MemberAccessExpression)?.Receiver)));
        }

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

        if(callee.DeclaringType is null)
        {
            throw new UnsupportedConstructException("call: local function");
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

        if(callee.Modifiers.ReturnsReadonlyRef || (callee.ReturnedLoanParameter is not null && !callee.Modifiers.IsRef))
        {
            Refuse("call: returns a reference or a loan");
        }

        return holder;
    }

    private void LowerChain(Constructor chain, bool sibling)
    {
        var plan = facts.Content.Call(chain);
        if(plan.Member is not Constructor target)
        {
            throw new UnsupportedConstructException("unresolved constructor delegation");
        }

        if(duties.ChainHandsOn() && chain.ChainArgumentsList.Any(argument => argument is not (LocalReferenceExpression or LiteralExpression)))
        {
            throw new UnsupportedConstructException("release: a parameter handed on by a constructor chain that also computes an argument");
        }

        var arguments = LowerArguments(plan, target.ParametersList, chain.ChainParameterTypes, false);
        if(sibling)
        {
            Emit(new DelegateConstruction(new MethodKey(target, self!.Type, []), arguments));
            return;
        }

        var parent = facts.Writer?.Base ?? throw new UnsupportedConstructException("base constructor without a layout");
        if(TypeClasses.Declaration(parent.Owner) is ClassType)
        {
            Emit(new DelegateConstruction(new MethodKey(target, parent.Owner, []), arguments));
            return;
        }

        var source = Hold(new Construct(chain, parent.Owner, target, arguments));
        foreach(var field in parent.Fields.Where(InheritedMembers.Inherited))
        {
            var value = Hold(new Read(chain, new MemberPlace(chain, source, field.Declaration, field.Type)));
            Emit(new Store(chain, new MemberPlace(chain, SelfHolder(chain), field.Declaration, field.Type), value));
        }
    }

    private List<LoweredArgument> LowerArguments(MemberRun plan, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound,
        bool parameterized, Action? receive = null, Func<Action<SlotCapture, Operand?>?>? values = null)
    {
        void validate()
        {
            if(plan.Inputs.Length != parameters.Count || plan.Inputs.Any(input => input.Source is null or SpreadExpression)
                || parameters.Any(parameter => parameter.IsFlattened))
            {
                throw new UnsupportedConstructException("call: spread, variadic or defaulted arguments");
            }

            if(plan.Inputs.Any(input => input.Mode == InputMode.Output))
            {
                Refuse("call: output argument");
            }

            if(parameterized && plan.Inputs.Length > 0 && bound?.Count != plan.Inputs.Length)
            {
                throw new UnsupportedConstructException("call: parameters of a generic without the types they were bound against");
            }
        }

        return Inputs(plan, receive, validate, values);
    }

    private List<LoweredArgument> Inputs(MemberRun plan, Action? receive, Action? validate = null, Func<Action<SlotCapture, Operand?>?>? values = null)
    {
        var inputs = new CallInput[plan.Inputs.Length];
        var passed = new List<LoweredArgument>();
        Action<SlotCapture, Operand?>? capture = null;
        void prepare()
        {
            capture = values?.Invoke();
            validate?.Invoke();
        }

        plan.Follow(() => receive?.Invoke(), (i, input) => inputs[i] = ReadInput(input), (i, input) =>
        {
            var value = Transfer(inputs[i]);
            passed.Add(new LoweredArgument(value, ProgramFacts.Transport(input.Mode), input.Formal, inputs[i].Slot));
        }, (slot, i) => capture?.Invoke(slot, i < 0 ? null : inputs[i].Value), prepare);
        return passed;
    }

    private readonly record struct CallInput(Operand Value, CloneExpression? Copy, IMistType Slot);

    private CallInput ReadInput(BoundInput input)
    {
        var argument = input.Source!;
        var slot = input.Target is { } target ? facts.Values.Canonical(target) : TypeOf(argument);
        var lent = input.Mode == InputMode.Lent;
        if(lent && ClassOf(slot) != TypeClass.Value)
        {
            throw new UnsupportedConstructException("parameter: an optional or a union of an owned struct lent as its lender's storage");
        }

        if(input.Location is { } locationPlan && (!lent || locationPlan.HasStorage))
        {
            var location = Acquire(locationPlan, retain: true) ?? throw new UnsupportedConstructException("reference argument without a place");
            MarkOwnership(argument, atArgument: true);
            return new CallInput(location, null, slot);
        }

        var copy = input.Copy;
        var operation = Entering(copy?.Source ?? argument, slot);
        var value = lent && copy is null ? new LocalPlace(argument, Capture(operation).Local) : Snapshot(Hold(operation));
        if(copy is null)
        {
            MarkOwnership(argument, atArgument: true);
        }

        return new CallInput(value, copy, slot);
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

    private ArgumentPassing Passing(Parameter parameter, IMistType closed)
    {
        var passing = ProgramFacts.Passing(parameter, closed);
        return passing == ProgramFacts.Written(parameter) || ClassOf(closed) == TypeClass.Value ? passing
            : throw new UnsupportedConstructException("parameter: an optional or a union of an owned struct lent as its lender's storage");
    }

    private Operation LowerNew(NewExpression creation)
    {
        if(TypeOf(creation) is ConstructedType { Definition: ClassType } closed && closed.TypeArguments.Any(argument => argument is UnknownType))
        {
            throw new UnsupportedConstructException("construction of a generic view closed with unknown");
        }

        var content = facts.Content.Of(creation);
        if(content.HasEntries && content.Construction.Any(action => action.Phase == ConstructionPhase.Entry
            && action.Site is not ObjectInitializerAssignment { Add: null, IsTargetFailed: false, Member: PropertyResult or FieldResult }))
        {
            Refuse("construction: initializer block");
        }

        var type = TypeOf(creation);
        if(TypeClasses.ArrayElement(type) is { } element)
        {
            return FilledArray(creation, type, element);
        }

        if(TypeClasses.SpanElement(type) is null && ValueClosings.Fields(type).Any())
        {
            return InitializeSlots(creation, type);
        }

        foreach(var action in content.Construction.Where(action => action.Phase == ConstructionPhase.Capture))
        {
            var capture = (SlotCapture)action.Site;
            locals[capture] = Capture(Lower(capture.Initializer)).Local;
        }

        if(creation.EmptySpreads.Count > 0)
        {
            Refuse("construction: closing, spread or context machinery");
        }

        if(TypeClasses.Declaration(type) is not (ClassType or StructType))
        {
            throw new UnsupportedConstructException("construction: not a class or struct");
        }

        var plan = facts.Content.Call(creation);
        var constructor = plan.Member as Constructor;
        if(constructor is { DeclaringType: null } && TypeClasses.Unaliased(creation.Type) is TypeParameter)
        {
            throw new UnsupportedConstructException("construction: unresolved constructor of a closed type parameter");
        }

        var arguments = LowerArguments(plan, constructor?.ParametersList ?? [], creation.ParameterTypes, TypeClasses.Unaliased(type) is ConstructedType);
        var instance = ProgramFacts.ImplicitDefault(plan, type) is { } initial
            ? Default(creation, initial)
            : new Construct(creation, type, constructor, arguments);
        return InitializeMembers(content, instance);
    }
}