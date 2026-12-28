using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operand SlotValue(object site, IMistType argument)
    {
        return argument switch
        {
            LiftedType literal => new Constant(site, literal.Value, literal.Type),
            CapturedValue captured when locals.TryGetValue(captured.Capture, out var local) => new LocalValue(site, local),
            TypeParameter slot => Hold(ReadParameter(site, slot)),
            _ => throw new UnsupportedConstructException($"missing run-time argument for {argument.Name}"),
        };
    }

    private Operand TestSlots(StepScope frame, object site, Operand subject, IReadOnlyList<SlotTest> tests, Action? matched, IMistType? boxed = null)
    {
        Operand test(SlotTest test)
        {
            var value = boxed is null
                ? Hold(ReadSlot(site, ProjectPart(site, subject, test.Path), test.Slot))
                : Hold(new Convert(site, ConvertKind.ClosingSlot, subject, ProgramFacts.Domain(test.Slot)) { Closing = (boxed, test.Slot) });
            if(test.Witness is { } witness)
            {
                return Hold(new BinaryOperation(site, BinaryOperatorKind.Equal, value, SlotValue(site, witness), Truth));
            }

            Operand compare(BinaryOperatorKind kind, BigInteger bound)
            {
                object literal = TypeClasses.Is(value.Type, WellKnownTypes.Boolean) ? !bound.IsZero : bound;
                return Hold(new BinaryOperation(site, kind, value, new Constant(site, literal, value.Type), Truth));
            }

            Operand inside(SlotInterval range)
            {
                if(range.Low is { } single && single == range.High)
                {
                    return compare(BinaryOperatorKind.Equal, single);
                }

                var checks = new List<Func<StepScope, Operand>>();
                if(range.Low is { } low)
                {
                    checks.Add(_ => compare(BinaryOperatorKind.GreaterThanOrEqual, low));
                }

                if(range.High is { } high)
                {
                    checks.Add(_ => compare(BinaryOperatorKind.LessThanOrEqual, high));
                }

                return All(frame, site, checks, null);
            }

            return Any(site, [.. test.Intervals.Select<SlotInterval, Func<Operand>>(range => () => inside(range))]);
        }

        return All(frame, site, [.. tests.Select<SlotTest, Func<StepScope, Operand>>(slot => _ => test(slot))], matched);
    }

    private Operation Relocate(StepScope frame, InvocationExpression call, MemberRun run, IMistType length)
    {
        var type = TypeOf(call);
        var element = TypeClasses.ArrayElement(type) ?? throw new UnsupportedConstructException("array relocation without an element");
        Operand? source = null;
        run.Follow(() => { }, (_, input) => source = Snapshot(Value(frame, input.Source!)), (_, _) => { }, (capture, index) =>
            locals[capture] = Capture(index < 0 ? Lower(frame, capture.Initializer) : new ArrayLength(call, source!, facts.Integer)).Local);
        var result = Capture(new AllocateArray(call, element, SlotValue(call, length), type));
        IndexedLoop(call, Hold(new ArrayLength(call, source!, facts.Integer)), position =>
        {
            var item = Hold(new Read(call, new ElementPlace(call, source!, position, element)));
            Emit(new Store(call, new ElementPlace(call, result, position, element), item));
        });
        return new Copy(call, result);
    }
}