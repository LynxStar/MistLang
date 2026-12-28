using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerInvocation(StepScope frame, InvocationExpression invocation, Operand? opened = null, IMistType? yields = null)
    {
        var plan = facts.Content.Call(invocation);
        if(plan.RelocationLength is { } length)
        {
            return Relocate(frame, invocation, plan, length);
        }

        if(plan.Kind == RunKind.Wait)
        {
            return LowerWait(frame, invocation, plan.ReceiverExpression!);
        }

        if(plan.Kind == RunKind.Caught)
        {
            return LowerAttempt(frame, invocation, plan);
        }

        if(plan.Kind == RunKind.Indirect)
        {
            return LowerValueCall(frame, invocation, plan);
        }

        if((plan.Member ?? invocation.Method) is not Method callee)
        {
            throw new UnsupportedConstructException("call: closing, spread or catch machinery");
        }

        if(IsLocalFunction(callee))
        {
            var localTarget = FunctionTarget(invocation, callee);
            return new Invoke(invocation, localTarget, Inputs(frame, plan, null), TypeOf(invocation));
        }

        if(callee.IsDerivedClone && plan.ReceiverExpression is { } original && FlatCopy(TypeOf(original)))
        {
            return new Clone(invocation, Snapshot(Value(frame, original)))
            {
                Target = ProgramFacts.Resolve(new MethodKey(callee, TypeClasses.Unaliased(TypeOf(original)), []), null),
            };
        }

        if(callee is { ClrReceiver: not null, SequenceLengthOperation: SequenceLengthOperation.Preserved, Name: "AsSpan" }
            && plan is { ReceiverExpression: { } source, Inputs.Length: 0, Conditional: false }
            && TypeClasses.SpanElement(TypeOf(invocation)) is not null)
        {
            return new Convert(invocation, ConvertKind.AsSpan, Value(frame, source), TypeOf(invocation));
        }

        if(plan.Association)
        {
            return Association(frame, invocation, plan);
        }

        if(callee is { ClrReceiver: not null, ReceiverBlock: { } projected })
        {
            return SuppliedExtension(frame, invocation, plan, callee.SourceDeclaration ?? callee, projected, opened, yields);
        }

        if(invocation.CatchAdapter is null && !callee.IsSupplied && callee.DeclaringBlock is { Receiver: not null } extension)
        {
            return ExtensionCall(frame, invocation, plan, callee.SourceDeclaration ?? callee, extension, opened, yields);
        }

        var typeArguments = plan.TypeArguments.Select(Close).ToList();
        var holder = CheckCallee(callee, typeArguments, (invocation.Receiver as MemberAccessExpression)?.Receiver);
        if(invocation.CatchAdapter is not null)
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
                if(Self is null)
                {
                    throw new UnsupportedConstructException("call: instance member without a receiver");
                }

                receiver = Snapshot(SelfHolder(invocation.Receiver));
            }
            else
            {
                receiver = opened is null ? Holder(frame, plan.ReceiverExpression!, retain: true) : Snapshot(opened);
            }
        }

        var result = yields ?? TypeOf(invocation);
        var extra = new List<LoweredArgument>();
        var passed = LowerArguments(frame, plan, callee.ParametersList, invocation.ParameterTypes, Parameterized(callee), receive,
            () => ValueArguments(frame, invocation, plan.TypeArguments, callee, typeArguments, extra));
        var owner = TypeClasses.Unaliased(holder ?? receiver!.Type);
        var selected = new MethodKey(callee.DefaultDeclaration ?? callee, owner, [.. typeArguments.Select(TypeClasses.Unaliased)]);
        if(selected.Declaration.DeclaringType is AbstractType contract)
        {
            var closing = ProgramFacts.SelectedClosing(contract, invocation, callee, plan, facts.Closing);
            selected = selected with { Contract = closing is null ? null : Close(closing) as ConstructedType };
        }

        var target = ProgramFacts.Invocation(selected, plan, OnSelf(receiver) ? facts.Writer : null);
        ApplyGatedMarks(invocation, receiver);

        passed.AddRange(extra);
        if(holder is not null && !callee.IsSupplied)
        {
            passed.AddRange(ClosingArguments(invocation, holder, WrittenOwner((invocation.Receiver as MemberAccessExpression)?.Receiver)));
        }

        return InvokeMember(frame, new Call(invocation, duties.Receiving(target, plan), receiver, passed, result));
    }

    private bool OnSelf(Operand? receiver)
    {
        return Self is { Kind: LoweredLocalKind.Self }
            && ((receiver is LocalPlace place && place.Local == Self) || (receiver is LocalValue value && value.Local == Self));
    }

    private static bool Parameterized(Method callee)
    {
        return callee.TypeParametersList.Count > 0 || (callee.DeclaringType is { } declaring && Enclosing(declaring).Count > 0);
    }

    private IMistType? CheckCallee(Method callee, List<IMistType> typeArguments, Expression? named)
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
            throw new UnsupportedConstructException($"call without a declaring type ({callee.Name})");
        }
        else if(callee is { DeclaringType: AbstractType, Modifiers.IsStatic: true })
        {
            throw new UnsupportedConstructException("call: static member of an abstract");
        }
        else if(callee.Modifiers.IsStatic)
        {
            holder = StaticHolder(callee.DeclaringType, named, "call");
        }

        if(callee.ReceiverBlock is not null || callee.ClosedBlock is not null)
        {
            Refuse("call: extension member");
        }

        return holder;
    }

    private void Forward(MethodKey target, Field field, List<LoweredLocal> parameters, IMistType result)
    {
        var receiver = new MemberPlace(method, SelfHolder(method), field, field.Type);
        LoweredArgument argument(LoweredLocal local)
        {
            Operand value = local.Passing == ArgumentPassing.Value ? new LocalValue(method, local) : new LocalPlace(method, local);
            return new LoweredArgument(value, local.Passing, local.Origin as Parameter, local.Type);
        }

        Operation call = method is MemberBody { Origin: Property }
            ? new GetProperty(method, target, receiver, result)
            : new Call(method, target, receiver, [.. parameters.Select(argument)], result);
        var value = Hold(call);
        Emit(new Return(method, OptionalUnionIsUnit(result) ? null : value));
    }

    private void LowerChain(StepScope frame, Constructor chain, bool sibling)
    {
        var parent = facts.Writer?.Base;
        if(!sibling && parent?.WholeValue is { } whole && chain.ChainArgumentsList.Count == 0 && facts.Content.Of(chain).Runs.IsEmpty)
        {
            var initial = Hold(Default(frame, chain, ProgramFacts.Default(parent.Owner)));
            Emit(new Store(chain, new MemberPlace(chain, SelfHolder(chain), whole, whole.Type), initial));
            return;
        }

        var plan = facts.Content.Call(chain);
        if(plan.Member is not Constructor target)
        {
            throw new UnsupportedConstructException("unresolved constructor delegation");
        }

        if(duties.ChainHandsOn() && chain.ChainArgumentsList.Any(argument => argument is not (LocalReferenceExpression or LiteralExpression)))
        {
            throw new UnsupportedConstructException("release: a parameter handed on by a constructor chain that also computes an argument");
        }

        var arguments = LowerArguments(frame, plan, target.ParametersList, chain.ChainParameterTypes, false);
        if(sibling)
        {
            arguments.AddRange(ClosingArguments(chain, Self!.Type, null));
            Emit(new DelegateConstruction(new MethodKey(target, Self.Type, []), arguments));
            return;
        }

        var owner = parent?.Owner ?? (target.DeclaringType is ClassType supplied ? ProgramFacts.DeclaringReceiver(Self!.Type, supplied) : null);
        if(owner is not null && TypeClasses.Declaration(owner) is ClassType)
        {
            arguments.AddRange(ClosingArguments(chain, owner, (chain.DeclaringType as ClassType)?.BaseType));
            Emit(new DelegateConstruction(new MethodKey(target, owner, []), arguments));
            return;
        }

        if(parent is null)
        {
            throw new UnsupportedConstructException("base constructor without a layout");
        }

        var source = Hold(new Construct(chain, parent.Owner, target, arguments));
        foreach(var field in parent.Fields.Where(InheritedMembers.Inherited))
        {
            var value = field.Declaration == parent.WholeValue ? source
                : Hold(new Read(chain, new MemberPlace(chain, source, field.Declaration, field.Type)));
            Emit(new Store(chain, new MemberPlace(chain, SelfHolder(chain), field.Declaration, field.Type), value));
        }
    }

    private List<LoweredArgument> LowerArguments(StepScope frame, MemberRun plan, IReadOnlyList<Parameter> parameters, IReadOnlyList<IMistType>? bound,
        bool parameterized, Action? receive = null, Func<Action<SlotCapture, Operand?>?>? values = null)
    {
        void validate()
        {
            if(plan.Inputs.Any(input => input.Mode == InputMode.Open))
            {
                throw new UnsupportedConstructException("call: open argument slot");
            }

            if(parameterized && plan.Inputs.Length > 0 && bound?.Count != parameters.Count)
            {
                throw new UnsupportedConstructException("call: parameters of a generic without the types they were bound against");
            }
        }

        return Inputs(frame, plan, receive, validate, values);
    }

    private List<LoweredArgument> Inputs(StepScope frame, MemberRun plan, Action? receive, Action? validate = null, Func<Action<SlotCapture, Operand?>?>? values = null)
    {
        var inputs = new CallInput[plan.Inputs.Length];
        var passed = new List<LoweredArgument>();
        var pack = facts.Content.Pack(plan);
        Action<SlotCapture, Operand?>? capture = null;
        void prepare()
        {
            capture = values?.Invoke();
            validate?.Invoke();
        }

        plan.Follow(() => receive?.Invoke(), (i, input) =>
        {
            if(input.Role != InputRole.SetterValue)
            {
                ReadArguments(frame, plan, inputs, i, input);
            }
        }, (i, input) =>
        {
            if(input.Role is InputRole.Default or InputRole.SetterValue)
            {
                return;
            }

            var value = Transfer(frame, inputs[i]);
            passed.Add(new LoweredArgument(value, ProgramFacts.Transport(input.Mode), input.Formal, inputs[i].Slot));
        }, (slot, i) => capture?.Invoke(slot, i < 0 ? null : inputs[i].Value), prepare);
        if(pack is { Whole: false } && plan.Member is Indexer or (Method { IsSupplied: false } and not { DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient }))
        {
            CollectPack(plan, pack, passed);
        }

        return passed;
    }

    private readonly record struct CallInput(Operand Value, CloneExpression? Copy, IMistType Slot);

    private CallInput ReadInput(StepScope frame, BoundInput input)
    {
        var argument = input.Source!;
        var slot = input.Target is { } target ? facts.Values.Canonical(target) : TypeOf(argument);
        var lent = input.Mode == InputMode.Lent;

        if(input.Location is { } locationPlan && (!lent || locationPlan.HasStorage))
        {
            var location = Acquire(frame, locationPlan, retain: true) ?? throw new UnsupportedConstructException("reference argument without a place");
            MarkOwnership(argument, atArgument: true);
            return new CallInput(location, null, slot);
        }

        var copy = input.Copy;
        var operation = Entering(frame, copy?.Source ?? argument, slot);
        var value = lent && copy is null ? new LocalPlace(argument, Capture(operation).Local) : Snapshot(Hold(operation));
        if(copy is null)
        {
            MarkOwnership(argument, atArgument: true);
        }

        return new CallInput(value, copy, slot);
    }

    private Operand Transfer(StepScope frame, CallInput input)
    {
        if(input.Copy is not { } copy)
        {
            return input.Value;
        }

        if(input.Value is Place || copy.CopiesOwnedFields || !Same(input.Value.Type, TypeOf(copy)))
        {
            throw new UnsupportedConstructException("copy into an owned parameter with nontrivial storage");
        }

        var value = Hold(AfterEvaluation(frame, copy, CopyValue(copy, input.Value)));
        MarkOwnership(copy, atArgument: true);
        return value;
    }

    private Operation LowerNew(StepScope frame, NewExpression creation)
    {
        var content = facts.Content.Of(creation);
        var type = TypeOf(creation);
        if(TypeClasses.ArrayElement(type) is { } element)
        {
            return FilledArray(frame, creation, type, element);
        }

        if(TypeClasses.SpanElement(type) is null && ValueClosings.Fields(type).Any())
        {
            return InitializeSlots(frame, creation, type);
        }

        ReadConstructionCaptures(frame, content, SaveCapture);

        if(TypeClasses.Declaration(type) is not (ClassType or StructType))
        {
            throw new UnsupportedConstructException("construction: not a class or struct");
        }

        var plan = facts.Content.Call(creation);
        if(plan.Kind == RunKind.Conversion)
        {
            return DeclaredCall(frame, creation, plan, creation.ParameterTypes);
        }

        var constructor = plan.Member as Constructor;
        if(constructor is { DeclaringType: null } && TypeClasses.Unaliased(creation.Type) is TypeParameter)
        {
            throw new UnsupportedConstructException("construction: unresolved constructor of a closed type parameter");
        }

        var arguments = LowerArguments(frame, plan, constructor?.ParametersList ?? [], creation.ParameterTypes, TypeClasses.Unaliased(type) is ConstructedType);
        var instance = ProgramFacts.ImplicitDefault(plan, type) is { } initial
            ? Default(frame, creation, initial)
            : new Construct(creation, type, constructor, arguments);
        return InitializeMembers(frame, content, instance);
    }
}