using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Operation LowerAction(StepScope frame, Expression site, IMistType type)
    {
        switch(facts.Content.Of(site).Value)
        {
            case ValueAction.TypeObject literal:
                return new Copy(site, new Constant(site, Close(literal.Referent), type, ConstantKind.TypeObject));

            case ValueAction.Identity identity:
                return new Copy(site, Value(frame, identity.Source));

            case ValueAction.Wrap wrap:
                var slot = facts.Values.Canonical(wrap.Payload);
                Operand payload;
                if(wrap.Absent)
                {
                    _ = Value(frame, wrap.Source);
                    payload = new Constant(site, null, slot, ConstantKind.Absent);
                }
                else
                {
                    payload = Hold(Entering(frame, wrap.Source, slot));
                }

                return new Convert(site, wrap.Success ? ConvertKind.Success : ConvertKind.Failure, payload, type);

            case ValueAction.Propagate propagation:
                var result = Snapshot(Value(frame, propagation.Source));
                var success = Hold(new Convert(site, ConvertKind.ResultTag, result, Truth));
                Emit(new Branch(site, success, new LoweredBlock(site), Scope(site, () =>
                {
                    locals[propagation.Error] = Capture(new Convert(site, ConvertKind.ResultValue, result, TypeOf(propagation.Error))).Local;
                    LowerReturn(frame, propagation.Failure);
                })));
                return OptionalUnionIsUnit(type)
                    ? new Copy(site, new Constant(site, null, type, ConstantKind.Unit))
                    : new Convert(site, ConvertKind.ResultValue, result, type);

            case ValueAction.View view when site is AsExpression { Captures.Count: 0 }:
                return view.Checked ? CheckedView(frame, site, type, view) : Entering(frame, view.Source, type);

            default:
                throw new UnsupportedConstructException($"expression: {site.GetType().Name}");
        }
    }

    private Copy MapPresent(object? origin, Operand value, IMistType to, Func<Operand, Operand>? apply = null)
    {
        var payload = Opens(value) ?? throw new UnsupportedConstructException("conversion: missing optional payload");
        var subject = Snapshot(value);
        var result = Temporary(to, origin);
        Emit(new Declare(origin, result, new Copy(origin, new Constant(origin, null, to, ConstantKind.Absent))));
        var test = Hold(new Test(origin, TestKind.IsPresent, subject, null, Truth));
        Emit(new Branch(origin, test, Scope(origin, () =>
        {
            var opened = Hold(new Convert(origin, ConvertKind.Unwrap, subject, payload));
            var converted = apply?.Invoke(opened) ?? Converted(opened, payload, to, origin);
            Emit(new Store(origin, new LocalPlace(origin, result), converted));
        }), null));
        return new Copy(origin, new LocalValue(origin, result));
    }

    private Copy MapUnion(object? origin, Operand value, IMistType to)
    {
        var subject = Snapshot(value);
        var result = Temporary(to, origin);
        Emit(new Declare(origin, result, new StorageDefault(origin, to)));
        foreach(var part in TypeClasses.Constituents(value.Type))
        {
            if(OptionalUnionIsUnit(part))
            {
                continue;
            }

            var test = Hold(new Test(origin, TestKind.Entry, subject, part, Truth));
            Emit(new Branch(origin, test, Scope(origin, () =>
            {
                var opened = Hold(new Convert(origin, ConvertKind.Take, subject, part));
                Emit(new Store(origin, new LocalPlace(origin, result), Converted(opened, part, to, origin)));
            }), null));
        }

        return new Copy(origin, new LocalValue(origin, result));
    }

    private Operation CheckedView(StepScope frame, Expression site, IMistType type, ValueAction.View view)
    {
        var subject = Snapshot(Value(frame, view.Source));
        var target = facts.Values.Canonical(view.Target);
        var result = Temporary(type, site);
        var place = new LocalPlace(site, result);
        Emit(new Declare(site, result, new Copy(site, new Constant(site, null, type, ConstantKind.Absent))));
        var test = RuntimeTest(frame, site, subject, target);
        Emit(new Branch(site, test, Scope(site, () =>
        {
            var narrowed = Hold(new Convert(site, ConvertKind.Take, subject, target));
            void store()
            {
                Emit(new Store(site, place, Converted(narrowed, target, type, site)));
            }

            if(facts.Content.SlotTests(target, view.Target) is { } tests)
            {
                _ = TestSlots(frame, site, narrowed, tests, store);
            }
            else if(view.Refinement is { } predicate)
            {
                Emit(new Branch(site, Matches(frame, predicate, narrowed, null), Scope(site, store), null));
            }
            else
            {
                store();
            }
        }), null));
        return new Copy(site, new LocalValue(site, result));
    }

    private Operand RuntimeTest(StepScope frame, object site, Operand subject, IMistType target)
    {
        _ = Supported(target, "tested type");
        return Any(site, [.. ConversionFacts.Probes(subject.Type, target).Select<ValueProbe, Func<Operand>>(probe => () => ProbeHeld(frame, site, subject, probe))]);
    }

    private Operand ProbeHeld(StepScope frame, object site, Operand subject, ValueProbe probe)
    {
        if(probe.Absent)
        {
            return Asked(site, TestKind.IsAbsent, subject);
        }

        var target = facts.Values.Canonical(probe.Type);
        var kind = TypeClasses.Unaliased(subject.Type) is UnknownType or UnionType || EnumFacts.TestsBox(subject.Type, target)
            ? TestKind.Holds : TestKind.IsType;
        var test = probe.Entry ? Hold(new Test(site, TestKind.Entry, subject, target, Truth) { Entry = probe.Type }) : Asked(site, kind, subject, target);
        if(probe.Lengths.Count == 0)
        {
            return test;
        }

        return All(frame, site, [_ => test, nested =>
        {
            var value = Hold(new Convert(site, ConvertKind.Take, subject, target));
            return All(nested, site, [.. probe.Lengths.Select<LengthTest, Func<StepScope, Operand>>(check => _ =>
                LengthIs(site, ProjectPart(site, value, check.Path), check.Length))], null);
        }], null);
    }

    private Operand ProjectPart(object site, Operand value, IReadOnlyList<int> path)
    {
        foreach(var index in path)
        {
            value = Hold(Projection(site, value, index));
        }

        return value;
    }

    private Operand LengthIs(object site, Operand value, int length)
    {
        var actual = Hold(new ArrayLength(site, value, facts.Integer));
        return Hold(new BinaryOperation(site, BinaryOperatorKind.Equal, actual, new Constant(site, length, facts.Integer), Truth));
    }
}