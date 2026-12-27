using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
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
        if(Close(slot) is LiftedType { Value: long or ulong or bool or char } closed && TypeClasses.IsPrimitive(closed.Type))
        {
            return new Copy(origin, new Constant(origin, closed.Value, closed.Type));
        }

        slot = slot.EnclosingParameter ?? slot;
        if(locals.TryGetValue(slot, out var local))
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
        if(ProgramFacts.IsLength(owner, slot))
        {
            return new ArrayLength(origin, carrier, facts.Integer);
        }

        if(ProgramFacts.Literal(owner, slot) is { } literal)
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
                var operation = operand is not null && capture.Initializer is MemberAccessExpression { Member: TypeResult { Type: TypeParameter source } }
                    ? ReadSlot(call, operand, source) : Entering(capture.Initializer, local.Type);
                Emit(new Declare(call, local, operation));
            }
        };
    }

    private List<Operand> TupleInputs(TupleLiteralExpression tuple)
    {
        var elements = new List<Operand>();
        foreach(var input in facts.Content.Operands(tuple))
        {
            elements.Add(Snapshot(Hold(Entering(input.Source, facts.Values.Canonical(input.Target!)))));
        }

        return elements;
    }

    private Operation LowerTuple(TupleLiteralExpression tuple, ITupleType shape)
    {
        return new Construct(tuple, shape, null, [.. TupleInputs(tuple).Select(value => new LoweredArgument(value, ArgumentPassing.Value, null))]);
    }

    private Operation LowerAllocation(Expression site, IMistType type, IMistType element)
    {
        if(facts.Content.Operands(site) is [{ Source: var size }, { Allocate: true }])
        {
            return new AllocateArray(site, element, Value(size), type) { OnStack = site is StackallocExpression };
        }

        throw new InvalidOperationException("Missing allocation size.");
    }

    private Operation LowerArray(ArrayLiteralExpression array, IMistType type, IMistType element)
    {
        LocalValue? result = null;
        foreach(var action in facts.Content.Operands(array))
        {
            if(action.Allocate)
            {
                var size = new Constant(array, array.Elements.Count, facts.Integer);
                result = Capture(new AllocateArray(array, element, size, type));
                continue;
            }

            var place = new ElementPlace(array, result!, new Constant(array, action.Position!.Value, facts.Integer), element);
            Emit(new Store(array, place, Hold(Entering(action.Source, facts.Values.Canonical(action.Target!)))));
        }

        return new Copy(array, result!);
    }

    private Operation InitializeSlots(Expression initial, Operation storage)
    {
        if(initial.Type is not ConstructedType { Definition: ConcreteType declaration } written || declaration.DefaultBlock is not null
            || declaration.FieldsList.Exists(field => !field.Modifiers.IsStatic && field.Initializer is not null))
        {
            throw new UnsupportedConstructException($"dependent initializer on {initial.Type.Name}");
        }

        var values = new List<(ClosedField Field, Operand Value)>();
        foreach(var field in ValueClosings.Fields(storage.Type))
        {
            var argument = written.TypeArguments[field.Slot!.Ordinal];
            var value = argument switch
            {
                CapturedValue captured when SlotCapture.Of(initial).Contains(captured.Capture) => Capture(Entering(captured.Capture.Initializer, field.Type)),
                TypeParameter parameter => Hold(ReadParameter(initial, parameter)),
                _ => throw new UnsupportedConstructException($"missing value for {field.Slot.Name}"),
            };
            values.Add((field, value));
        }

        var result = Capture(storage);
        Operand holder = declaration is StructType ? new LocalPlace(initial, result.Local) : result;
        foreach(var (field, value) in values)
        {
            Emit(new Store(initial, new MemberPlace(initial, holder, field.Declaration, field.Type), value));
        }

        return new Copy(initial, result);
    }
}