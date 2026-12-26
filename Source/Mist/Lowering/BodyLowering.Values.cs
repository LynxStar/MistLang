using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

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
        if(TypeClasses.ArrayElement(owner) is not null && slot.Ordinal == 1)
        {
            return new ArrayLength(origin, carrier, facts.Integer);
        }

        if(owner is ConstructedType construction && construction.Definition == slot.DeclaringType
            && construction.TypeArguments[slot.Ordinal] is LiftedType literal)
        {
            return new Copy(origin, new Constant(origin, literal.Value, literal.Type));
        }

        if(ValueClosings.Fields(owner).FirstOrDefault(field => field.Slot == slot) is { } field)
        {
            return new Read(origin, new MemberPlace(origin, carrier, field.Declaration, field.Type));
        }

        throw new UnsupportedConstructException($"read of {slot.Name} on {owner.Name}");
    }

    private Action<int, Operand>? ValueArguments(InvocationExpression call, IReadOnlyList<IMistType> written,
        MethodKey target, List<LoweredArgument> extra)
    {
        var reads = new List<(int Argument, int Index, TypeParameter Slot)>();
        var closing = target.Close().Closing;
        foreach(var slot in ValueClosings.Parameters(target.Declaration, closing))
        {
            var argument = written[slot.Ordinal];
            var domain = ValueClosings.Domain(slot);
            if(argument is CapturedValue captured && call.Captures.Contains(captured.Capture))
            {
                var initial = captured.Capture.Initializer;
                if(initial is MemberAccessExpression { Member: TypeResult { Type: TypeParameter source } } read
                    && Array.FindIndex(call.Arguments.ToArray(), item => ReferenceEquals(item, read.Receiver)) is var index && index >= 0)
                {
                    reads.Add((index, extra.Count, source));
                    extra.Add(null!);
                    continue;
                }

                extra.Add(new LoweredArgument(Capture(Entering(initial, domain)), ArgumentPassing.Value, null, domain));
            }
            else if(argument is TypeParameter parameter)
            {
                extra.Add(new LoweredArgument(Hold(ReadParameter(call, parameter)), ArgumentPassing.Value, null, domain));
            }
            else
            {
                throw new UnsupportedConstructException($"call: missing carrier for {slot.Name}");
            }
        }

        if(call.Captures.Any(capture => !written.Contains(capture.Value)))
        {
            throw new UnsupportedConstructException($"call: additional captures on {target.Declaration.Name}");
        }

        return reads.Count == 0 ? null : (index, operand) =>
        {
            foreach(var read in reads)
            {
                if(read.Argument == index)
                {
                    var value = Hold(ReadSlot(call, operand, read.Slot));
                    extra[read.Index] = new LoweredArgument(value, ArgumentPassing.Value, null);
                }
            }
        };
    }

    private Operation LowerTuple(TupleLiteralExpression tuple, ITupleType shape)
    {
        var elements = new List<Evaluated>();
        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            elements.Add(Mark(Hold(Entering(tuple.Elements[i], shape.ElementTypes[i]))));
        }

        var values = Settle(elements);
        return new Construct(tuple, shape, null, [.. values.Select(value => new LoweredArgument(value, ArgumentPassing.Value, null))]);
    }

    private Operation LowerArray(ArrayLiteralExpression array, IMistType type, IMistType element)
    {
        var size = new Constant(array, array.Elements.Count, facts.Integer);
        var result = Capture(new AllocateArray(array, element, size, type));
        for(var i = 0; i < array.Elements.Count; i++)
        {
            var place = new ElementPlace(array, result, new Constant(array, i, facts.Integer), element);
            Emit(new Store(array, place, Hold(Entering(array.Elements[i], element))));
        }

        return new Copy(array, result);
    }

    private Operation LowerDefault(DefaultExpression initial, IMistType type)
    {
        if(ClassOf(type) == TypeClass.Optional)
        {
            return new Copy(initial, new Constant(initial, null, type, ConstantKind.Absent));
        }

        if(TypeClasses.Declaration(type) is not StructType || initial.Type is not ConstructedType written)
        {
            throw new UnsupportedConstructException($"default of {type.Name}");
        }

        var result = Capture(new StorageDefault(initial, type));
        foreach(var field in ValueClosings.Fields(type))
        {
            var argument = written.TypeArguments[field.Slot!.Ordinal];
            var value = argument switch
            {
                CapturedValue captured when initial.Captures.Contains(captured.Capture) => Entering(captured.Capture.Initializer, field.Type),
                TypeParameter parameter => ReadParameter(initial, parameter),
                _ => throw new UnsupportedConstructException($"default: missing value for {field.Slot.Name}"),
            };
            Emit(new Store(initial, new MemberPlace(initial, new LocalPlace(initial, result.Local), field.Declaration, field.Type), Hold(value)));
        }

        return new Copy(initial, result);
    }
}