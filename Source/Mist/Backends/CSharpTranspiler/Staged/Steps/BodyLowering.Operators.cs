using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Call ConversionCall(Expression origin, IMistType slot)
    {
        if(facts.Content.Operator(origin) is not
            { Member: CastOperator { Modifiers.IsStatic: true, Body: not null, DeclaringType: ConcreteType owner } op } plan)
        {
            throw new UnsupportedConstructException("conversion without a declared body");
        }

        var holder = plan.Closing.EnclosingInstantiation(owner, interner: null);
        var target = new MethodKey(op, holder is null ? owner : Close(holder), []);
        var arguments = LowerArguments(plan, op.ParametersList, [slot], Parameterized(op));
        return new Call(origin, target, null, arguments, TypeOf(origin));
    }

    private Call Indexed(IndexExpression index, IMistType type)
    {
        var plan = facts.Content.Call(index);
        Operand? receiver = null;
        Operand? offset = null;
        plan.Follow(() => receiver = Snapshot(Value(plan.ReceiverExpression!)), (_, input) => offset = Value(input.Source!), (_, _) => { });
        return Indexed(index, (Indexer)plan.Member!, receiver!, offset!, type);
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var input = facts.Content.Call(origin).Inputs[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), ProgramFacts.Transport(input.Mode), input.Formal, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operand Listed(ListPattern list, Operand subject)
    {
        var reads = facts.Content.Of(list).Pattern!;
        var array = TypeClasses.SequenceElement(subject.Type);
        if(Opens(subject) is not null || (reads.HasSlice && reads.Count && array is null))
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        var tests = new List<Func<Operand>>();
        foreach(var read in reads.Tests)
        {
            tests.Add(() =>
            {
                if(read is not ListPosition position)
                {
                    var size = new Constant(list, reads.RequiredLength, facts.Integer);
                    Operation length = facts.Content.Getter(list) is { } count ? GetterCall(list, count, subject, facts.Integer)
                        : array is not null ? new ArrayLength(list, subject, facts.Integer)
                        : throw new UnsupportedConstructException("list pattern without a count");
                    var comparison = reads.HasSlice ? BinaryOperatorKind.GreaterThanOrEqual : BinaryOperatorKind.Equal;
                    return Hold(new BinaryOperation(list, comparison, Hold(length), size, Truth));
                }

                var element = position.Element;
                Operand index = new Constant(list, Math.Abs(position.Offset), facts.Integer);
                if(element.IsSlice)
                {
                    var first = Hold(IndexValue(element, index, false, facts.Index!));
                    var count = new Constant(element, reads.RequiredLength - position.Offset, facts.Integer);
                    var last = Hold(IndexValue(element, count, true, facts.Index!));
                    var range = Hold(new Construct(element, facts.Range!, null,
                        [new(first, ArgumentPassing.Value, null), new(last, ArgumentPassing.Value, null)]));
                    var slice = new ElementPlace(element, subject, range, Close(element.ScrutineeType!));
                    return Matches(element.Subpattern!, Hold(new Read(element, slice)));
                }

                if(position.Offset < 0)
                {
                    index = Hold(IndexValue(element, index, true, facts.Index!));
                }

                Operation item = facts.Content.Of(element).Runs.FirstOrDefault()?.Member is Indexer getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(element.Subpattern!, Hold(item));
            });
        }

        return All(list, tests, null);
    }
}