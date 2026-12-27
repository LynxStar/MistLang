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

    private Operation CheckedClone(BinaryExpression site, IMistType type, ValueAction.CheckedClone action, List<Operand> inputs)
    {
        var key = MethodKey.Plain(action.Helper);
        var arguments = inputs.Select((value, i) => new LoweredArgument(value, ArgumentPassing.Value, action.Helper.ParametersList[i]));
        var checkedValue = Hold(new Call(site, key, null, [.. arguments], action.Helper.ReturnType));
        var success = Hold(new Data.Convert(site, ConvertKind.ResultTag, checkedValue, Truth));
        var result = Temporary(type, site);
        Emit(new Declare(site, result, null));
        LoweredBlock arm(bool ok)
        {
            return Scope(site, () =>
            {
                var payload = ok ? ProgramFacts.Backing(action.Success)!.Type : action.Error;
                var value = Hold(new Data.Convert(site, ConvertKind.ResultValue, checkedValue, payload));
                if(ok)
                {
                    value = Hold(CopyCall(ProgramFacts.Wrap(action.Success)!, value, action.Success, site));
                }

                var wrapped = Hold(new Data.Convert(site, ok ? ConvertKind.Success : ConvertKind.Failure, value, type));
                Emit(new Store(site, new LocalPlace(site, result), wrapped));
            });
        }

        Emit(new Branch(site, success, arm(true), arm(false)));
        return new Copy(site, new LocalValue(site, result));
    }

    private Operation ConversionCall(StepScope frame, Expression origin, IMistType slot)
    {
        if(facts.Content.Of(origin).Value is ValueAction.RegexConversion conversion)
        {
            var input = Value(frame, conversion.Source);
            return conversion.Compile
                ? new Construct(origin, TypeOf(origin), null, [new(input, ArgumentPassing.Value, null)])
                : new Data.Convert(origin, ConvertKind.Text, input, TypeOf(origin));
        }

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
        return new MethodKey(op, Close(holder ?? (IMistType)owner), [.. types]);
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

    private Call Indexed(MemberRun run, Indexer indexer, Operand receiver, Operand index, IMistType type)
    {
        var target = MemberBody.Index(indexer, receiver.Type);
        return ProjectedCall(run, target, receiver, [index], type);
    }

    private Call ProjectedCall(MemberRun run, MethodKey target, Operand receiver, Operand[] values, IMistType type)
    {
        var origin = run.Site;
        var slots = target.Close().Parameters;
        var arguments = new List<LoweredArgument>();
        foreach(var (index, value) in values.Index())
        {
            var input = run.Inputs[index];
            var slot = slots[index];
            arguments.Add(new LoweredArgument(Converted(value, value.Type, slot, origin), ProgramFacts.Transport(input.Mode), input.Formal, slot));
        }

        return new Call(origin, target, receiver, arguments, type);
    }

    private Operation LowerSlice(StepScope frame, IndexExpression index, MemberRun slice, IMistType type)
    {
        var receiver = Snapshot(Value(frame, index.Receiver));
        var range = Snapshot(Value(frame, index.Index));
        var length = facts.Content.Getter(index) is { } count ? Hold(GetterCall(index, count, receiver, facts.Integer))
            : new Constant(index, 0, facts.Integer);
        var start = Hold(new RangeOffset(index, range, length, true, facts.Integer));
        var end = Hold(new RangeOffset(index, range, length, false, facts.Integer));
        return SliceCall(slice, receiver, start, Difference(index, end, start), type);
    }

    private Operand Difference(object origin, Operand left, Operand right)
    {
        return Hold(new BinaryOperation(origin, BinaryOperatorKind.Subtract, left, right, facts.Integer));
    }

    private Call SliceCall(MemberRun run, Operand receiver, Operand start, Operand length, IMistType type)
    {
        var key = ProgramFacts.Resolve(new MethodKey((Method)run.Member!, receiver.Type, []), null);
        return ProjectedCall(run, key, receiver, [start, length], type);
    }

    private Operand Listed(StepScope frame, ListPattern list, Operand subject, Observations? shared)
    {
        var reads = facts.Content.Of(list).Pattern!;
        var array = TypeClasses.SequenceElement(subject.Type);
        if(Opens(subject) is { } payload)
        {
            return WhenPresent(frame, list, subject, payload, (nested, opened) => Listed(nested, list, opened, shared));
        }

        Operand? measured = null;
        var tests = new List<Func<StepScope, Operand>>();
        foreach(var read in reads.Tests)
        {
            tests.Add(nested =>
            {
                if(read is not ListPosition position)
                {
                    var size = new Constant(list, reads.RequiredLength, facts.Integer);
                    measured = facts.Content.Getter(list) is { } count
                        ? Observed(list, shared?.Members.Find(path => path.Declaration == count), () => Hold(GetterCall(list, count, subject, facts.Integer)))
                        : array is not null ? Hold(new ArrayLength(list, subject, facts.Integer))
                        : throw new UnsupportedConstructException("list pattern without a count");
                    var comparison = reads.HasSlice ? BinaryOperatorKind.GreaterThanOrEqual : BinaryOperatorKind.Equal;
                    return Hold(new BinaryOperation(list, comparison, measured, size, Truth));
                }

                var element = position.Element;
                var run = facts.Content.Of(element).Runs.FirstOrDefault();
                var type = Close(element.ScrutineeType!);
                Operand index = new Constant(list, Math.Abs(position.Offset), facts.Integer);
                if(element.IsSlice)
                {
                    if(run is { Member: Method })
                    {
                        var width = Difference(element, measured!, new Constant(element, reads.RequiredLength, facts.Integer));
                        return Matches(nested, element.Subpattern!, Hold(SliceCall(run, subject, index, width, type)));
                    }

                    var first = Hold(IndexValue(element, index, false, facts.Index!));
                    var count = new Constant(element, reads.RequiredLength - position.Offset, facts.Integer);
                    var last = Hold(IndexValue(element, count, true, facts.Index!));
                    var range = Hold(new Construct(element, facts.Range!, null,
                        [new(first, ArgumentPassing.Value, null), new(last, ArgumentPassing.Value, null)]));
                    Operation slice = run?.Member is Indexer rangeGetter ? Indexed(run, rangeGetter, subject, range, type)
                        : array is not null ? new Read(element, new ElementPlace(element, subject, range, type))
                        : throw new UnsupportedConstructException("list pattern without a slice accessor");
                    return Matches(nested, element.Subpattern!, Hold(slice));
                }

                if(position.Offset < 0)
                {
                    index = position.RelativeToCount
                        ? Difference(element, measured!, index)
                        : Hold(IndexValue(element, index, true, facts.Index!));
                }

                Operation item = run?.Member is Indexer getter ? Indexed(run, getter, subject, index, type)
                    : array is not null ? new Read(element, new ElementPlace(element, subject, index, array))
                    : throw new UnsupportedConstructException("list pattern without an indexer");
                return Matches(nested, element.Subpattern!, Hold(item));
            });
        }

        return All(frame, list, tests, null);
    }
}