using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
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
        if((TypeClasses.ArrayElement(owner) ?? TypeClasses.SpanElement(owner)) is not null && slot.Ordinal == 1)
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
        if(call.Captures.Any(capture => !written.Contains(capture.Value)))
        {
            throw new UnsupportedConstructException($"call: additional captures on {target.Declaration.Name}");
        }

        if(target.Arguments.IsEmpty)
        {
            return null;
        }

        var reads = new List<(int Index, TypeParameter Slot, LoweredLocal Result)>();
        var closing = TypeSubstitution.ForMethod(target.Declaration, target.Arguments);
        foreach(var slot in ValueClosings.Parameters(target.Declaration, closing))
        {
            var argument = written[slot.Ordinal];
            var domain = ValueClosings.Domain(slot);
            Operand value;
            if(argument is CapturedValue captured && call.Captures.Contains(captured.Capture))
            {
                var initial = captured.Capture.Initializer;
                if(initial is MemberAccessExpression { Member: TypeResult { Type: TypeParameter source } } read
                    && CarrierIndex(call, read.Receiver) is { } index)
                {
                    var local = Temporary(domain, initial);
                    reads.Add((index, source, local));
                    value = new LocalValue(initial, local);
                }
                else
                {
                    value = Capture(Entering(initial, domain));
                }
            }
            else
            {
                value = argument is TypeParameter parameter
                    ? Hold(ReadParameter(call, parameter))
                    : throw new UnsupportedConstructException($"call: missing carrier for {slot.Name}");
            }

            extra.Add(new LoweredArgument(value, ArgumentPassing.Value, null, domain));
        }

        return reads.Count == 0 ? null : (index, operand) =>
        {
            foreach(var read in reads)
            {
                if(read.Index == index)
                {
                    Emit(new Declare(call, read.Result, ReadSlot(call, operand, read.Slot)));
                }
            }
        };
    }

    private static int? CarrierIndex(InvocationExpression call, Expression receiver)
    {
        for(var i = 0; i < call.Arguments.Count; i++)
        {
            var argument = call.Arguments[i];
            if(ReferenceEquals(argument, receiver) || (argument is ImplicitConversionExpression conversion && ReferenceEquals(conversion.Operand, receiver)))
            {
                return i;
            }
        }

        return null;
    }

    private Operation LowerTuple(TupleLiteralExpression tuple, ITupleType shape)
    {
        var elements = new List<Operand>();
        for(var i = 0; i < tuple.Elements.Count; i++)
        {
            elements.Add(Snapshot(Hold(Entering(tuple.Elements[i], shape.ElementTypes[i]))));
        }

        return new Construct(tuple, shape, null, [.. elements.Select(value => new LoweredArgument(value, ArgumentPassing.Value, null))]);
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