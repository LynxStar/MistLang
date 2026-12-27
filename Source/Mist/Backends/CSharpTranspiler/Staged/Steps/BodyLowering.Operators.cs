using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private static bool Intrinsic(IMistType type)
    {
        return TypeClasses.IsPrimitive(ProgramFacts.Backing(type)?.Type ?? type);
    }

    private Operand Unwrapped(Operand operand, object? origin)
    {
        return ProgramFacts.Backing(operand.Type) is { } backing
            ? Converted(operand, operand.Type, backing.Type, origin) : operand;
    }

    private Operation Wrapped(Expression origin, IMistType type, Func<IMistType, Operation> operation)
    {
        if(ProgramFacts.Backing(type) is not { } backing)
        {
            return operation(type);
        }

        var key = ProgramFacts.Wrap(type) ?? throw new UnsupportedConstructException("operator without a conversion from its intrinsic source");
        return CopyCall(key, Hold(operation(backing.Type)), type, origin);
    }

    private Operation ConversionCall(StepScope frame, Expression origin, IMistType slot)
    {
        if(facts.Content.Operator(origin) is not { Member: CastOperator { Body: not null } or CastOperator { CopiesClone: true } } plan)
        {
            throw new UnsupportedConstructException("conversion: declared step without a body");
        }

        if(!plan.Conditional)
        {
            return DeclaredCall(frame, origin, plan, [slot]);
        }

        if(plan.Inputs is not [{ Source: { } source, Mode: InputMode.Value }] || SlotCapture.Of(origin).Count != 0
            || TypeClasses.Payload(TypeOf(origin)) is not { } result)
        {
            throw new UnsupportedConstructException("conversion: conditional transfer with captures or a loan");
        }

        var key = OperatorKey(plan);
        return MapPresent(origin, Value(frame, source), TypeOf(origin), opened =>
        {
            var copy = Hold(CopyCall(key, opened, result, origin));
            return Converted(copy, result, TypeOf(origin), origin);
        });
    }

    private MethodKey OperatorKey(MemberRun plan)
    {
        if(plan.Member is not Method { Modifiers.IsStatic: true, DeclaringType: ConcreteType owner } op)
        {
            throw new UnsupportedConstructException("operator: declared operator");
        }

        var holder = plan.Closing.EnclosingInstantiation(owner, interner: null);
        var types = op.TypeParametersList.Select(parameter => Close(plan.Closing.Apply(parameter, interner: null)));
        return new MethodKey(op, holder is null ? owner : Close(holder), [.. types]);
    }

    private Call DeclaredCall(StepScope frame, Expression origin, MemberRun plan, IReadOnlyList<IMistType>? slots)
    {
        var target = OperatorKey(plan);
        var extra = new List<LoweredArgument>();
        var arguments = LowerArguments(frame, plan, target.Declaration.ParametersList, slots, Parameterized(target.Declaration),
            values: () => ValueArguments(frame, origin, plan.TypeArguments, target.Declaration, target.Arguments, extra));
        arguments.AddRange(extra);
        return OperatorCall(origin, target, arguments, TypeOf(origin), plan);
    }

    private Call OperatorCall(object? origin, MethodKey target, List<LoweredArgument> arguments, IMistType result, MemberRun? plan)
    {
        foreach(var field in ValueClosings.Fields(target.Owner))
        {
            var slot = field.Slot!;
            var value = ProgramFacts.OperatorCarrier(target.Declaration, slot) is { } index
                ? Hold(ReadSlot(origin, arguments[index].Value, slot))
                : plan is not null ? SlotValue(plan.Site, plan.Closing.Apply(slot, null))
                : throw new UnsupportedConstructException("conversion: missing dependent argument");
            arguments.Add(new LoweredArgument(value, ArgumentPassing.Value, null, field.Type));
        }

        return new Call(origin, target, null, arguments, result);
    }

    private Call Indexed(object origin, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        var input = facts.Content.Call(origin).Inputs[0];
        var slot = target.Close().Parameters[0];
        var argument = new LoweredArgument(Converted(index, index.Type, slot, origin), ProgramFacts.Transport(input.Mode), input.Formal, slot);
        return new Call(origin, target, receiver, [argument], type);
    }

    private Operand Listed(StepScope frame, ListPattern list, Operand subject)
    {
        var reads = facts.Content.Of(list).Pattern!;
        var array = TypeClasses.SequenceElement(subject.Type);
        if(Opens(subject) is not null || (reads.HasSlice && reads.Count && array is null))
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        var tests = new List<Func<StepScope, Operand>>();
        foreach(var read in reads.Tests)
        {
            tests.Add(nested =>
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
                    return Matches(nested, element.Subpattern!, Hold(new Read(element, slice)));
                }

                if(position.Offset < 0)
                {
                    index = Hold(IndexValue(element, index, true, facts.Index!));
                }

                Operation item = facts.Content.Of(element).Runs.FirstOrDefault()?.Member is Indexer getter ? Indexed(element, getter, subject, index, Close(element.ScrutineeType!))
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(nested, element.Subpattern!, Hold(item));
            });
        }

        return All(frame, list, tests, null);
    }
}