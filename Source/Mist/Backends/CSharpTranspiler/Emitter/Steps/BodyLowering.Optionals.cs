using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

/// <summary>
/// Opening an optional or a union always follows the test that allows it, in the branch where the test held, so no step
/// ever reads a payload that might not be there.
/// </summary>
internal sealed partial class BodyLowering
{
    private Operand Along(IReadOnlyList<(ConvertKind Kind, IMistType To)> route, Operand value, object? origin)
    {
        foreach(var (kind, to) in route)
        {
            value = Hold(new Convert(origin, kind, value, to));
        }

        return value;
    }

    private IMistType? Opens(Operand subject)
    {
        return ClassOf(subject.Type) == TypeClass.Optional ? TypeClasses.Payload(subject.Type) : null;
    }

    private Operand Asked(object origin, TestKind kind, Operand subject, IMistType? tested = null)
    {
        return Hold(new Test(origin, kind, subject, tested, Truth));
    }

    private Operand WhenPresent(StepScope frame, object origin, Operand subject, IMistType payload, Func<StepScope, Operand, Operand> then)
    {
        return All(frame, origin,
        [
            _ => Asked(origin, TestKind.IsPresent, subject),
            nested => then(nested, Hold(new Convert(origin, ConvertKind.Unwrap, subject, payload))),
        ], null);
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) TestedComposite(StepScope frame,
        TypeTestPattern typed, Operand subject, IMistType target, PatternSuccess match)
    {
        if(match.Test == SubjectTest.Absent)
        {
            return (Asked(typed, TestKind.IsAbsent, subject), null);
        }

        if(match.Test == SubjectTest.Whole)
        {
            if(match.Local is { } whole)
            {
                Bind(frame, whole, subject, typed);
            }

            return (Answer(typed, true), null);
        }

        if(match.Opens is not { } openedType)
        {
            var written = Close(typed.Constituent ?? typed.NarrowedType);
            throw new UnsupportedConstructException($"pattern: type test through a union for {Describe(written)}, which is no constituent of it");
        }

        var payload = facts.Values.Canonical(openedType);
        var holds = match.Test == SubjectTest.Present ? Asked(typed, TestKind.IsPresent, subject) : RuntimeTest(frame, typed, subject, openedType);
        if(OptionalUnionIsUnit(payload))
        {
            if(match.Local is { IsDiscard: false })
            {
                throw new UnsupportedConstructException("pattern: binding of the unit value a union holds");
            }

            return (holds, null);
        }

        var extraction = match.Test == SubjectTest.Present ? ConvertKind.Unwrap : ConvertKind.Take;
        List<(ConvertKind Kind, IMistType To)> narrows = [(extraction, payload)];
        if(facts.Content.SlotTests(payload, match) is null && ConversionFacts.Preserves(payload, target) && (Same(payload, target) || ConversionFacts.RequiredLength(target) is null))
        {
            if(match.Local is { IsDiscard: false } binding)
            {
                Operand opened()
                {
                    if(frame.Loan is { } loan && ReferenceEquals(loan.Value, subject))
                    {
                        foreach(var (index, part) in loan.Parts.Index())
                        {
                            if(Same(part, payload))
                            {
                                return new MemberPlace(typed, new LocalPlace(typed, loan.Source), new LentPart(index), part);
                            }
                        }
                    }

                    return Along(narrows, subject, typed);
                }

                Emit(new Branch(typed, holds, Scope(typed, () => Bind(frame, binding, opened(), typed)), null));
            }

            return (holds, narrows);
        }

        var test = All(frame, typed,
        [
            _ => holds,
            nested =>
            {
                var (inner, further) = TestedCore(nested, typed, Hold(new Convert(typed, extraction, subject, payload)),
                    facts.Content.Match(typed, payload) with { Binding = match.Binding });
                narrows.AddRange(further ?? []);
                return inner;
            },
        ], null);
        return (test, narrows);
    }

    private Operation LowerNarrowed(LocalReferenceExpression narrowed)
    {
        var type = TypeOf(narrowed);
        var read = new LocalValue(narrowed, LocalOf(narrowed.Local));
        if(Same(read.Type, type))
        {
            return new Copy(narrowed, read);
        }

        return NarrowedPayload(read.Type, type) is not null
            ? new Convert(narrowed, ConvertKind.Unwrap, read, type)
            : Conversion(new Copy(narrowed, read), read.Type, type, narrowed);
    }

    private IMistType? NarrowedPayload(IMistType storage, IMistType target)
    {
        return TypeClasses.Payload(storage) is { } payload && Same(facts.Values.Canonical(payload), target)
            ? target : null;
    }

    private Place NarrowedPlace(LocalReferenceExpression source, LocalPlace whole)
    {
        var type = TypeOf(source);
        if(Same(whole.Type, type))
        {
            return whole;
        }

        var payload = NarrowedPayload(whole.Type, type) ?? throw new UnsupportedConstructException("optional narrowing requiring a change of payload storage");
        var present = Asked(source, TestKind.IsPresent, new LocalValue(source, whole.Local));
        Emit(new Branch(source, present, new LoweredBlock(source), Scope(source, () => Emit(new Unreachable(source)))));
        return new PayloadPlace(source, whole, payload);
    }

    private Operand TextOfOptional(GuardedValue choice, Operand value, IMistType payload, Expression origin, IMistType text)
    {
        var result = Temporary(text, origin);
        var place = new LocalPlace(origin, result);
        Emit(new Declare(origin, result, null));
        var present = Asked(origin, TestKind.IsPresent, value);
        LoweredBlock open()
        {
            return Scope(origin, () =>
            {
                var opened = Hold(new Convert(origin, ConvertKind.Unwrap, value, payload));
                Emit(new Store(origin, place, TypeClasses.Is(payload, WellKnownTypes.String) ? opened : Hold(Format(origin, opened, text))));
            });
        }

        var nothing = new Constant(origin, WellKnownTypes.Void.Name, text, ConstantKind.SourceText);
        var (positive, negative) = choice.Presence(open, _ => Scope(origin, () => Emit(new Store(origin, place, nothing))));
        Emit(new Branch(origin, present, positive, negative));
        return new LocalValue(origin, result);
    }

    private Operation LowerCoalesce(StepScope frame, CoalesceExpression coalesce)
    {
        var type = TypeOf(coalesce);
        var choice = facts.Content.Of(coalesce).Choice!;
        if(choice.AlwaysPresent)
        {
            return Entering(frame, choice.Guard, type);
        }

        var subject = Value(frame, choice.Guard);
        if(ConversionFacts.GuardedPayload(subject.Type) is not { } payload)
        {
            throw new UnsupportedConstructException($"coalescing: over {Describe(subject.Type)}");
        }

        var result = Temporary(type, coalesce);
        var place = new LocalPlace(coalesce, result);
        Emit(new Declare(coalesce, result, null));
        var present = Asked(coalesce, TestKind.IsPresent, subject);
        var (positive, negative) = choice.Presence(() => Scope(coalesce, () =>
        {
            var opened = Hold(new Convert(coalesce, ConvertKind.Unwrap, subject, payload));
            Emit(new Store(coalesce, place, Converted(opened, payload, type, coalesce)));
        }), fallback => Scope(fallback, () => Emit(new Store(coalesce, place, Hold(Entering(frame, fallback!, type))))));
        Emit(new Branch(coalesce, present, positive, negative));
        return new Copy(coalesce, new LocalValue(coalesce, result));
    }

    private IMistType Present(MemberAccessExpression access)
    {
        return facts.Values.ValueType(Close(access.PresentType ?? access.Type));
    }

    private Operand Reached(Operand opened)
    {
        return ClassOf(opened.Type) == TypeClass.Value && opened is LocalValue read ? new LocalPlace(read.Origin, read.Local) : opened;
    }

    private Operation LowerConditionalRead(StepScope frame, MemberAccessExpression access)
    {
        return WherePresent(frame, access, TypeOf(access), opened =>
        {
            if(IsSequenceLength(access))
            {
                return new ArrayLength(access, ReceiverValue(opened), facts.Integer);
            }

            if(PlaceOf(frame, access, opened) is { } place)
            {
                return new Read(access, place);
            }

            return Getter(access, conditional: true) is var (property, receiver)
                ? LowerGetter(frame, access, property, receiver, opened)
                : throw new UnsupportedConstructException("access: conditional, of a member outside the supported places");
        });
    }

    private Operation LowerConditionalCall(StepScope frame, InvocationExpression call)
    {
        return WherePresent(frame, call, TypeOf(call), opened =>
        {
            var declared = call.Method?.ReturnType ?? call.Type;
            if(TypeClasses.Unaliased(opened.Type) is ConstructedType closed)
            {
                declared = TypeSubstitution.ForReceiver(closed).Apply(declared, interner: null);
            }

            var yields = Close(declared);
            if(TypeParameterOccurrences.In(yields).Count > 0)
            {
                throw new UnsupportedConstructException("call: conditional access to a member whose result the call's type arguments decide");
            }

            return LowerInvocation(frame, call, opened, yields);
        });
    }

    private Operation WherePresent(StepScope frame, Expression origin, IMistType type, Func<Operand, Operation> present)
    {
        var choice = facts.Content.Of(origin).Choice!;
        var receiver = choice.Guard;
        var plan = facts.Content.Location(receiver);
        var stored = plan.OpensStorage ? Acquire(frame, plan) : null;
        if(stored is not null)
        {
            _ = Supported(stored.Type, "receiver");
        }

        var subject = stored is null ? Value(frame, receiver) : Hold(new Read(receiver, stored));
        if(ConversionFacts.GuardedPayload(subject.Type) is not { } payload)
        {
            throw new UnsupportedConstructException($"access: conditional through {Describe(subject.Type)}");
        }

        var unit = choice.Negative == GuardResult.Skip || OptionalUnionIsUnit(type);
        var absentMember = TypeClasses.Unaliased(type) is UnionType alternatives && TypeClasses.Payload(type) is null
            ? alternatives.Constituents.FirstOrDefault(OptionalUnion.IsVoid) : null;
        if(!unit && absentMember is null && ClassOf(type) != TypeClass.Optional)
        {
            throw new UnsupportedConstructException($"access: conditional that yields {Describe(type)}");
        }

        var result = unit ? null : Temporary(type, origin);
        if(result is not null)
        {
            Emit(new Declare(origin, result, null));
        }

        var holds = Asked(origin, TestKind.IsPresent, subject);
        var (positive, negative) = choice.Presence(() => Scope(origin, () =>
        {
            var value = present(stored is null
                ? Reached(Hold(new Convert(origin, ConvertKind.Unwrap, subject, payload)))
                : new PayloadPlace(origin, stored, payload));
            if(result is not null)
            {
                Emit(new Store(origin, new LocalPlace(origin, result), Converted(Hold(value), value.Type, type, origin)));
            }
            else if(value is Call)
            {
                Emit(new Evaluate(origin, value));
            }
        }), _ => result is null ? null
            : Scope(origin, () =>
            {
                var absent = absentMember is not null
                    ? Hold(new Convert(origin, ConvertKind.Enter, new Constant(origin, null, absentMember, ConstantKind.Unit), type))
                    : new Constant(origin, null, type, ConstantKind.Absent);
                Emit(new Store(origin, new LocalPlace(origin, result), absent));
            }));
        Emit(new Branch(origin, holds, positive!, negative));
        return new Copy(origin, result is null ? new Constant(origin, null, type, ConstantKind.Unit) : new LocalValue(origin, result));
    }
}