using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Operation SaveSpread(SpreadSourceExpression source)
    {
        var saved = Capture(Lower(source.Operand));
        locals[source] = saved.Local;
        return new Copy(source, saved);
    }

    private void ReadArguments(MemberRun run, CallInput[] inputs, int index, BoundInput input)
    {
        if(input.Role == InputRole.EmptySpread)
        {
            Discard(input.Source is SpreadExpression empty ? empty.Operand : input.Source!);
            return;
        }

        if(input.Source is not SpreadExpression spread)
        {
            inputs[index] = ReadInput(input);
            return;
        }

        if(input.Projection is null)
        {
            throw new UnsupportedConstructException("call: spread without a closed projection");
        }

        var tuple = Snapshot(Value(spread.Operand));
        for(var i = index; i < inputs.Length && run.Inputs[i] is { Projection: { } position } part && part.Index == input.Index; i++)
        {
            if(part.Mode != InputMode.Value || part.Target is null)
            {
                throw new UnsupportedConstructException("call: spread into a reference or open slot");
            }

            var value = Hold(Projection(spread, tuple, position));
            var slot = facts.Values.Canonical(part.Target);
            inputs[i] = new CallInput(Converted(value, value.Type, slot, spread), null, slot);
        }
    }

    private void CollectPack(MemberRun run, InputPack pack, List<LoweredArgument> passed)
    {
        var type = facts.Values.Canonical(pack.Type);
        var count = run.For(pack.Formal).Count();
        var elements = passed.GetRange(pack.Ordinal, count);
        Operand value;
        if(TypeClasses.ArrayElement(type) is { } element)
        {
            var size = new Constant(run.Site, count, facts.Integer);
            value = Capture(new AllocateArray(run.Site, element, size, type));
            foreach(var (index, argument) in elements.Index())
            {
                var target = new ElementPlace(run.Site, value, new Constant(run.Site, index, facts.Integer), element);
                Emit(new Store(run.Site, target, argument.Value));
            }
        }
        else
        {
            value = type is ITupleType tuple && tuple.ElementTypes.Count == count
                ? Hold(new Construct(run.Site, type, null, elements))
                : throw new UnsupportedConstructException("call: open or non-array parameter pack");
        }

        passed.RemoveRange(pack.Ordinal, count);
        passed.Insert(pack.Ordinal, new LoweredArgument(value, ArgumentPassing.Value, pack.Formal, type));
    }

    private static Read Projection(object origin, Operand value, int index)
    {
        var type = TypeClasses.Unaliased(value.Type);
        if(((type as NamedTupleType)?.Underlying ?? type as TupleType) is not { } tuple || index >= tuple.ElementTypes.Count)
        {
            throw new UnsupportedConstructException("tuple projection without a closed position");
        }

        return new Read(origin, new MemberPlace(origin, value, tuple.PositionalFields[index], tuple.ElementTypes[index]));
    }

    private void Deconstruct(TupleDeconstructionStatement tuple)
    {
        if(tuple.Captures.Count > 0)
        {
            throw new UnsupportedConstructException("tuple deconstruction with dependent captures");
        }

        var value = Snapshot(Value(tuple.Initializer));
        foreach(var (index, target) in tuple.Targets.Index())
        {
            var write = facts.Content.Introduction(tuple, target);
            var part = Projection(tuple, value, index);
            var local = LocalOf(target);
            Operation initial;
            if(write.Conversion is { Operand: ElementReadExpression read } conversion)
            {
                locals[read] = Capture(part).Local;
                initial = Entering(conversion, local.Type);
            }
            else
            {
                initial = Same(part.Type, local.Type) ? part : new Copy(tuple, Converted(Hold(part), part.Type, local.Type, tuple));
            }

            Emit(new Declare(tuple, local, initial));
        }
    }
}