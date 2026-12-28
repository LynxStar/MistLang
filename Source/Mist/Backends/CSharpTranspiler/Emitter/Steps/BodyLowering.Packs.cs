using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operation SaveSpread(StepScope frame, SpreadSourceExpression source)
    {
        var saved = Capture(Lower(frame, source.Operand));
        locals[source] = saved.Local;
        return new Copy(source, saved);
    }

    private void ReadArguments(StepScope frame, MemberRun run, CallInput[] inputs, int index, BoundInput input)
    {
        if(input.Role == InputRole.EmptySpread)
        {
            Discard(frame, input.Source is SpreadExpression empty ? empty.Operand : input.Source!);
            return;
        }

        if(input.Source is not SpreadExpression spread)
        {
            var context = input.Source is LambdaExpression
                ? frame with { Quoted = frame.Quoted || run.Query, FreshElement = duties.ProducesFresh(run) } : frame;
            inputs[index] = ReadInput(context, input);
            return;
        }

        if(input.Projection is null)
        {
            throw new UnsupportedConstructException("call: spread without a closed projection");
        }

        var tuple = Snapshot(Value(frame, spread.Operand));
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
        var value = TypeClasses.ArrayElement(type) is { } element
            ? PackArray(run.Site, type, element, elements.Select(argument => argument.Value).ToArray())
            : type is ITupleType tuple && tuple.ElementTypes.Count == count
                ? Hold(new Construct(run.Site, type, null, elements))
                : throw new UnsupportedConstructException("call: open or non-array parameter pack");

        passed.RemoveRange(pack.Ordinal, count);
        passed.Insert(pack.Ordinal, new LoweredArgument(value, ArgumentPassing.Value, pack.Formal, type));
    }

    private LocalValue PackArray(object site, IMistType type, IMistType element, IReadOnlyList<Operand> elements)
    {
        var size = new Constant(site, elements.Count, facts.Integer);
        var value = Capture(new AllocateArray(site, element, size, type));
        foreach(var (index, item) in elements.Index())
        {
            var target = new ElementPlace(site, value, new Constant(site, index, facts.Integer), element);
            Emit(new Store(site, target, item));
        }

        return value;
    }

    private static Read Projection(object? origin, Operand value, int index)
    {
        var type = TypeClasses.Unaliased(value.Type);
        if(((type as NamedTupleType)?.Underlying ?? type as TupleType) is not { } tuple || index >= tuple.ElementTypes.Count)
        {
            throw new UnsupportedConstructException("tuple projection without a closed position");
        }

        return new Read(origin, new MemberPlace(origin, value, tuple.PositionalFields[index], tuple.ElementTypes[index]));
    }

    private void Deconstruct(StepScope frame, TupleDeconstructionStatement tuple)
    {
        ReadCaptures(frame, facts.Content.Of(tuple));
        var value = Snapshot(Value(frame, tuple.Initializer));
        foreach(var (index, target) in tuple.Targets.Index())
        {
            var write = facts.Content.Introduction(tuple, target);
            var part = Projection(tuple, value, index);
            BindElement(frame, tuple, write, target, part);
            if(duties.Element(target) is { IsOwed: true } release)
            {
                HoldUntilExit(frame, tuple, target, new LocalPlace(tuple, LocalOf(target)), release.IsGuarded, true);
            }
        }
    }
}