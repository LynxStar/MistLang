using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation ReadParameter(object origin, TypeParameter slot)
    {
        var source = facts.Content.ValueOf(slot, method);
        if(source.Constant is LiftedType { Value: long or ulong or bool or char } closed && TypeClasses.IsPrimitive(closed.Type))
        {
            return new Copy(origin, new Constant(origin, closed.Value, closed.Type));
        }

        slot = source.Slot;
        if(!source.OnReceiver && locals.TryGetValue(slot, out var local))
        {
            return new Copy(origin, new LocalValue(origin, local));
        }

        if(self is not null && facts.Writer?.Fields.FirstOrDefault(field => field.Slot == slot) is { } field)
        {
            return new Read(origin, new MemberPlace(origin, SelfHolder(origin), field.Declaration, field.Type));
        }

        throw new UnsupportedConstructException($"value parameter {slot.Name} without storage");
    }

    private Operation ReadSlot(object origin, Operand carrier, TypeParameter slot)
    {
        var owner = TypeClasses.Unaliased(carrier.Type);
        var source = ProgramFacts.Carrier(owner, slot);
        if(source.Length)
        {
            return new ArrayLength(origin, carrier, facts.Integer);
        }

        if(source.Literal is { } literal)
        {
            return new Copy(origin, new Constant(origin, literal.Value, literal.Type));
        }

        if(ValueClosings.Fields(owner).FirstOrDefault(field => field.Slot == slot) is { } field)
        {
            return new Read(origin, new MemberPlace(origin, carrier, field.Declaration, field.Type));
        }

        throw new UnsupportedConstructException($"read of {slot.Name} on {owner.Name}");
    }

    private Action<SlotCapture, Operand?>? ValueArguments(InvocationExpression call, IReadOnlyList<IMistType> written,
        Method method, IReadOnlyList<IMistType> arguments, List<LoweredArgument> extra)
    {
        if(call.Captures.Any(capture => !written.Contains(capture.Value)))
        {
            throw new UnsupportedConstructException($"call: additional captures on {method.Name}");
        }

        if(arguments.Count == 0)
        {
            return null;
        }

        var reads = new Dictionary<SlotCapture, LoweredLocal>();
        var closing = TypeSubstitution.ForMethod(method, arguments);
        foreach(var slot in ProgramFacts.Parameters(method, closing))
        {
            var argument = written[slot.Ordinal];
            var domain = ProgramFacts.Domain(slot);
            Operand value;
            if(argument is CapturedValue captured && call.Captures.Contains(captured.Capture))
            {
                var initial = captured.Capture.Initializer;
                if(!reads.TryGetValue(captured.Capture, out var local))
                {
                    local = Temporary(domain, initial);
                    reads.Add(captured.Capture, local);
                }

                value = new LocalValue(initial, local);
            }
            else
            {
                value = argument is TypeParameter parameter
                    ? Hold(ReadParameter(call, parameter))
                    : throw new UnsupportedConstructException($"call: missing carrier for {slot.Name}");
            }

            extra.Add(new LoweredArgument(value, ArgumentPassing.Value, null, domain));
        }

        return (capture, operand) =>
        {
            if(reads.TryGetValue(capture, out var local))
            {
                var operation = operand switch
                {
                    null => Entering(capture.Initializer, local.Type),
                    _ when ProgramFacts.CarrierSlot(capture) is { } source => ReadSlot(call, operand, source),
                    _ => new Copy(call, Converted(operand, operand.Type, local.Type, call)),
                };
                Emit(new Declare(call, local, operation));
            }
        };
    }

    private List<Operand> TupleInputs(TupleLiteralExpression tuple)
    {
        var elements = new List<Operand>();
        foreach(var input in facts.Content.Of(tuple).Operands)
        {
            elements.Add(Snapshot(Hold(Entering((Expression)input.Source, input.Target!))));
        }

        return elements;
    }

    private Operation LowerTuple(TupleLiteralExpression tuple, ITupleType shape)
    {
        return new Construct(tuple, shape, null, [.. TupleInputs(tuple).Select(value => new LoweredArgument(value, ArgumentPassing.Value, null))]);
    }

    private Operation LowerAllocation(Expression site, IMistType type, IMistType element)
    {
        if(facts.Content.Of(site).Operands is [{ Source: Expression size }, { Use: OperandUse.Allocate }])
        {
            return new AllocateArray(site, element, Value(size), type) { OnStack = site is StackallocExpression };
        }

        throw new InvalidOperationException("Missing allocation size.");
    }

    private Operation LowerArray(ArrayLiteralExpression array, IMistType type, IMistType element)
    {
        LocalValue? result = null;
        foreach(var action in facts.Content.Of(array).Operands)
        {
            if(action.Use == OperandUse.Allocate)
            {
                var size = new Constant(array, array.Elements.Count, facts.Integer);
                result = Capture(new AllocateArray(array, element, size, type));
                continue;
            }

            var place = new ElementPlace(array, result!, new Constant(array, action.Position!.Value, facts.Integer), element);
            Emit(new Store(array, place, Hold(Entering((Expression)action.Source, element))));
        }

        return new Copy(array, result!);
    }

    private Operation InitializeSlots(Expression initial, Operation storage)
    {
        if(initial.Type is not ConstructedType { Definition: ConcreteType declaration } || declaration.DefaultBlock is not null
            || declaration.FieldsList.Exists(field => !field.Modifiers.IsStatic && field.Initializer is not null))
        {
            throw new UnsupportedConstructException($"dependent initializer on {initial.Type.Name}");
        }

        var values = new Dictionary<object, Operand>();
        LocalValue? result = null;
        var construction = facts.Content.Of(initial).Construction;
        var fields = ValueClosings.Fields(storage.Type).ToArray();
        foreach(var action in construction)
        {
            switch(action.Phase)
            {
                case ConstructionPhase.Capture:
                    var source = (SlotCapture)action.Site;
                    var destination = construction.FirstOrDefault(item => item.Phase == ConstructionPhase.Install && item.Argument == source.Value);
                    if(fields.FirstOrDefault(field => field.Slot == destination?.Site) is { } target)
                    {
                        values[source] = Capture(Entering(source.Initializer, target.Type));
                    }

                    break;
                case ConstructionPhase.Forward:
                    if(fields.FirstOrDefault(field => field.Slot == action.Site) is { } slot)
                    {
                        values[slot] = Hold(ReadParameter(initial, (TypeParameter)action.Argument!));
                    }

                    break;
                case ConstructionPhase.Construct or ConstructionPhase.Zero:
                    result = Capture(storage);
                    break;
                case ConstructionPhase.Install:
                    if(fields.FirstOrDefault(field => field.Slot == action.Site) is { } stored)
                    {
                        var capture = (action.Argument as CapturedValue)?.Capture;
                        if(!values.TryGetValue((object?)capture ?? stored, out var value))
                        {
                            throw new UnsupportedConstructException($"missing value for {stored.Slot!.Name}");
                        }

                        Operand holder = declaration is StructType ? new LocalPlace(initial, result!.Local) : result!;
                        Emit(new Store(initial, new MemberPlace(initial, holder, stored.Declaration, stored.Type), value));
                    }

                    break;
            }
        }

        return new Copy(initial, result!);
    }
}