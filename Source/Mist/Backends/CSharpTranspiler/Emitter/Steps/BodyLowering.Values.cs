using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Copy ReadProjection(StepScope frame, Expression access, IMistType projected)
    {
        ReadCaptures(frame, facts.Content.Of(access));
        return new Copy(access, SlotValue(access, projected));
    }

    private Operation ReadParameter(object origin, TypeParameter slot)
    {
        var source = facts.Content.ValueOf(slot, method);
        if(source.Constant is LiftedType { Value: long or ulong or bool or char } closed && TypeClasses.IsPrimitive(closed.Type))
        {
            return new Copy(origin, new Constant(origin, closed.Value, closed.Type));
        }

        slot = source.Slot;
        if(locals.TryGetValue(slot, out var local))
        {
            return new Copy(origin, new LocalValue(origin, local));
        }

        if(ProgramFacts.ExtensionReceiver(method) is { } receiver && ProgramFacts.ExtensionSlot(method, slot) is { } projected)
        {
            return ReadSlot(origin, new LocalValue(origin, locals[receiver]), projected);
        }

        if(Self is not null && facts.Writer is { } writer && TypeClasses.Declaration(writer.Owner) is ConcreteType owner)
        {
            var argument = ProgramFacts.Argument(owner, slot);
            if(argument is LiftedType literal)
            {
                return new Copy(origin, SlotValue(origin, literal));
            }

            if(writer.Fields.FirstOrDefault(field => field.Slot == argument) is { } field)
            {
                return new Read(origin, new MemberPlace(origin, SelfHolder(origin), field.Declaration, field.Type));
            }
        }

        throw new UnsupportedConstructException($"value parameter {slot.Name} without storage");
    }

    private Operation ReadSlot(object? origin, Operand carrier, TypeParameter slot)
    {
        var owner = TypeClasses.Unaliased(carrier.Type);
        if(TypeClasses.Declaration(owner) is ConcreteType declaration)
        {
            var argument = ProgramFacts.Argument(declaration, slot);
            if(argument is LiftedType fixedValue)
            {
                return new Copy(origin, new Constant(origin, fixedValue.Value, fixedValue.Type));
            }

            slot = argument as TypeParameter ?? slot;
        }

        var source = ProgramFacts.Carrier(owner, slot);
        if(source.Length)
        {
            return new ArrayLength(origin, carrier, facts.Integer);
        }

        if(source.Literal is { } literal)
        {
            return new Copy(origin, new Constant(origin, literal.Value, literal.Type));
        }

        if(slot.DeclaringType is AbstractType contract
            && ProgramFacts.DeclaringReceiver(owner, contract) is ConstructedType closed && ProgramFacts.StoredSlots(contract, closed).Contains(slot))
        {
            return new Call(origin, MemberBody.ValueSlot(slot, closed), carrier, [], ProgramFacts.Domain(slot));
        }

        if(ValueClosings.Fields(owner).FirstOrDefault(field => field.Slot == slot) is { } field)
        {
            return new Read(origin, new MemberPlace(origin, carrier, field.Declaration, field.Type));
        }

        throw new UnsupportedConstructException($"read of {slot.Name} on {owner.Name}");
    }

    private Action<SlotCapture, Operand?>? ValueArguments(StepScope frame, Expression call, IReadOnlyList<IMistType> written,
        Method method, IReadOnlyList<IMistType> arguments, List<LoweredArgument> extra)
    {
        var reads = SlotCapture.Of(call).ToDictionary(capture => capture, capture => Temporary(Close(capture.Type), capture));
        var closing = TypeSubstitution.ForMethod(method, arguments);
        foreach(var slot in ProgramFacts.Parameters(method, closing))
        {
            var argument = ProgramFacts.CallArgument(method, written, slot);
            var domain = ProgramFacts.Domain(slot);
            Operand value;
            if(argument is CapturedValue captured && reads.ContainsKey(captured.Capture))
            {
                var initial = captured.Capture.Initializer;
                value = new LocalValue(initial, reads[captured.Capture]);
            }
            else
            {
                value = ArgumentValue(call, argument, domain);
            }

            extra.Add(new LoweredArgument(value, ArgumentPassing.Value, null, domain));
        }

        return (capture, operand) =>
        {
            if(reads.TryGetValue(capture, out var local))
            {
                var operation = operand switch
                {
                    null => Entering(frame, capture.Initializer, local.Type),
                    _ when ProgramFacts.CarrierSlot(capture) is { } source => ReadSlot(call, operand, source),
                    _ => new Copy(call, Converted(operand, operand.Type, local.Type, call)),
                };
                locals[capture] = local;
                Emit(new Declare(call, local, operation));
            }
        };
    }

    private List<Operand> AggregateInputs(StepScope frame, Expression tuple)
    {
        var elements = new List<Operand>();
        foreach(var input in facts.Content.Of(tuple).Operands)
        {
            elements.Add(Snapshot(Hold(Entering(frame, (Expression)input.Source, facts.Values.Canonical(input.Target!)))));
        }

        return elements;
    }

    private Operation LowerAggregate(StepScope frame, Expression tuple, IMistType shape)
    {
        return AggregateValue(tuple, shape, AggregateInputs(frame, tuple));
    }

    private static Construct AggregateValue(Expression tuple, IMistType shape, IReadOnlyList<Operand> parts)
    {
        return new Construct(tuple, shape, null, [.. parts.Select(value => new LoweredArgument(value, ArgumentPassing.Value, null))]);
    }

    private Operation LowerArray(StepScope frame, Expression array, IMistType type, IMistType element)
    {
        LocalValue? result = null;
        var actions = facts.Content.Of(array).Operands;
        foreach(var action in actions)
        {
            if(action.Use == OperandUse.Allocate)
            {
                var size = new Constant(array, actions.Count(input => input.Use == OperandUse.StoreElement), facts.Integer);
                result = Capture(new AllocateArray(array, element, size, type));
                continue;
            }

            var place = new ElementPlace(array, result!, new Constant(array, action.Position!.Value, facts.Integer), element);
            var value = action.Source is ValueAction.TypeObject literal
                ? new Constant(array, Close(literal.Referent), element, ConstantKind.TypeObject)
                : Hold(Entering(frame, (Expression)action.Source, element));
            Emit(new Store(array, place, value));
        }

        return new Copy(array, result!);
    }

    private Operand ArgumentValue(object site, IMistType? argument, IMistType domain)
    {
        return argument is null or UnknownType or UnknownValueType ? Hold(new StorageDefault(site, domain)) : SlotValue(site, argument);
    }

    private List<LoweredArgument> ClosingArguments(object site, IMistType owner, IMistType? written)
    {
        var arguments = new List<LoweredArgument>();
        foreach(var field in ValueClosings.Fields(owner))
        {
            var value = ArgumentValue(site, ProgramFacts.ClosingArgument(written, field.Slot!), field.Type);
            arguments.Add(new LoweredArgument(value, ArgumentPassing.Value, null, field.Type));
        }

        return arguments;
    }

    private Operation InitializeSlots(StepScope frame, Expression site, IMistType type)
    {
        var content = facts.Content.Of(site);
        if(type is not ConstructedType { Definition: ConcreteType owner } || owner.DefaultBlock is not null)
        {
            throw new UnsupportedConstructException($"dependent default block on {type.Name}");
        }

        ReadConstructionCaptures(frame, content, SaveCapture);

        var creation = site as NewExpression;
        var target = creation?.Constructor is { DeclaringType: not null } selected ? selected : facts.Values.Implicit(owner);
        var slots = ClosingArguments(site, type, site.Type);
        var arguments = creation is null || creation.Type is TypeParameter ? [] : LowerArguments(frame, facts.Content.Call(creation), target.ParametersList, creation.ParameterTypes, true);
        return InitializeMembers(frame, content, new Construct(site, type, target, [.. arguments, .. slots]));
    }

    private void InstallFields(Constructor constructor)
    {
        if(Self is null || facts.Writer is not { } table || constructor.DeclaringType is not ConcreteType owner)
        {
            return;
        }

        var construction = facts.Content.Of(constructor).Construction;
        if(construction.Any(action => action.Phase == ConstructionPhase.Sibling))
        {
            return;
        }

        if(owner is ClassType child && table.Base is { } parent && !construction.Any(action => action.Phase == ConstructionPhase.Base)
            && ValueClosings.Fields(parent.Owner).Any())
        {
            var target = ProgramFacts.ImplicitBase(child, facts.Values);
            Emit(new DelegateConstruction(new MethodKey(target, parent.Owner, []), ClosingArguments(constructor, parent.Owner, owner.BaseType)));
        }

        if(!ValueClosings.Fields(Self.Type).Any())
        {
            return;
        }

        Operand value(TypeParameter slot)
        {
            return SlotValue(constructor, ProgramFacts.Argument(owner, slot));
        }

        foreach(var field in table.Fields.Where(field => field.Slot is not null))
        {
            var stored = new MemberPlace(constructor, SelfHolder(constructor), field.Declaration, field.Type);
            Emit(new Store(constructor, stored, value(field.Slot!)));
        }

        foreach(var field in table.Fields.Where(field => !field.Declaration.Modifiers.IsStatic && field.Initializer is not null))
        {
            var key = field.Initializer!;
            var arguments = ValueClosings.Fields(key.Owner).Select(input =>
                new LoweredArgument(value(input.Slot!), ArgumentPassing.Value, null, input.Type)).ToArray();
            var initial = Hold(new Call(constructor, key, null, arguments, field.Type));
            Emit(new Store(constructor, new MemberPlace(constructor, SelfHolder(constructor), field.Declaration, field.Type), initial));
        }
    }
}