using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

/// <summary>
/// Optionals and unions. A value of either is held like any other value; what is written out here is each time one is
/// made, asked what it holds, or opened. Opening always follows the test that allows it, in the branch where the test
/// held, so no step ever reads a payload that might not be there.
/// </summary>
internal sealed partial class BodyLowering
{
    private List<(ConvertKind Kind, IMistType To)>? Route(IMistType from, IMistType to)
    {
        if(Conversion(from, to) is { } direct)
        {
            return [(direct, to)];
        }

        var plain = ClassOf(from) is TypeClass.Primitive or TypeClass.Reference or TypeClass.Value;
        return ClassOf(to) switch
        {
            TypeClass.Optional when plain => Through(from, TypeClasses.Payload(to)!, ConvertKind.Present, to),
            TypeClass.Union when plain && Entered(from, to) is { } constituent => Through(from, constituent, ConvertKind.Enter, to),
            TypeClass.Union when ClassOf(from) is TypeClass.Union or TypeClass.Optional
                && TypeClasses.Constituents(from).All(part => TypeClasses.Constituents(to).Any(held => Same(part, held))) => [(ConvertKind.Spread, to)],
            _ => null,
        };
    }

    private List<(ConvertKind Kind, IMistType To)>? Through(IMistType from, IMistType held, ConvertKind into, IMistType to)
    {
        if(Same(from, held))
        {
            return [(into, to)];
        }

        return Conversion(from, held) is { } first ? [(first, held), (into, to)] : null;
    }

    private IMistType? Entered(IMistType from, IMistType union)
    {
        var constituents = TypeClasses.Constituents(union);
        if(constituents.FirstOrDefault(constituent => Same(from, constituent)) is { } own)
        {
            return own;
        }

        var admitting = constituents.Where(constituent => !OptionalUnionIsUnit(constituent) && Conversion(from, constituent) is not null).ToList();
        return admitting.Count == 1 ? admitting[0] : null;
    }

    private Operand Unclassed(string reason, IMistType type, object? origin, params IMistType[] about)
    {
        var named = false;
        foreach(var mentioned in about)
        {
            if(TypeClasses.Constituents(mentioned).Count > 0 && ClassOf(mentioned) == TypeClass.Unsupported)
            {
                _ = Supported(mentioned, "value");
                named = true;
            }
        }

        if(!named)
        {
            Refuse(reason);
        }

        return new Constant(origin, null, type);
    }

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
        if(facts.Truth is null)
        {
            Refuse("pattern: no boolean type at hand");
        }

        return Hold(new Test(origin, kind, subject, tested, Truth));
    }

    private Operand WhenPresent(object origin, Operand subject, IMistType payload, Func<Operand, Operand> then)
    {
        return All(origin,
        [
            () => Asked(origin, TestKind.IsPresent, subject),
            () => then(Hold(new Convert(origin, ConvertKind.Unwrap, subject, payload))),
        ], null);
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) TestedOptional(TypeTestPattern typed, Operand subject, IMistType target)
    {
        var payload = TypeClasses.Payload(subject.Type)!;
        if(typed.TestsAbsence || OptionalUnionIsUnit(target))
        {
            return (Asked(typed, TestKind.IsAbsent, subject), null);
        }

        if(Same(subject.Type, target))
        {
            if(typed.Binding is { } whole)
            {
                Bind(whole, subject, typed);
            }

            return (Answer(typed, true), null);
        }

        List<(ConvertKind Kind, IMistType To)> narrows = [(ConvertKind.Unwrap, payload)];
        if(Conversion(payload, target) is ConvertKind.Retype or ConvertKind.Upcast)
        {
            var present = Asked(typed, TestKind.IsPresent, subject);
            if(typed.Binding is { IsDiscard: false } binding)
            {
                Emit(new Branch(typed, present, Scope(typed, () => Bind(binding, Along(narrows, subject, typed), typed)), null));
            }

            return (present, narrows);
        }

        var test = WhenPresent(typed, subject, payload, opened =>
        {
            var (inner, further) = Tested(typed, opened, opened: true);
            narrows.AddRange(further ?? []);
            return inner;
        });
        return (test, narrows);
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) TestedUnion(TypeTestPattern typed, Operand subject, IMistType target)
    {
        if(Same(subject.Type, target))
        {
            if(typed.Binding is { } whole)
            {
                Bind(whole, subject, typed);
            }

            return (Answer(typed, true), null);
        }

        var written = Close(typed.Constituent ?? typed.NarrowedType);
        if(TypeClasses.Constituents(subject.Type).FirstOrDefault(part => Same(part, written)) is not { } constituent)
        {
            return (Refused($"pattern: type test through a union for {Describe(written)}, which is no constituent of it", Truth, typed), null);
        }

        var holds = Asked(typed, TestKind.Holds, subject, constituent);
        if(OptionalUnionIsUnit(constituent))
        {
            if(typed.Binding is { IsDiscard: false })
            {
                Refuse("pattern: binding of the unit value a union holds");
            }

            return (holds, null);
        }

        List<(ConvertKind Kind, IMistType To)> narrows = [(ConvertKind.Take, constituent)];
        if(Conversion(constituent, target) is ConvertKind.Retype or ConvertKind.Upcast)
        {
            if(typed.Binding is { IsDiscard: false } binding)
            {
                Emit(new Branch(typed, holds, Scope(typed, () => Bind(binding, Along(narrows, subject, typed), typed)), null));
            }

            return (holds, narrows);
        }

        var test = All(typed,
        [
            () => holds,
            () =>
            {
                var (inner, further) = Tested(typed, Hold(new Convert(typed, ConvertKind.Take, subject, constituent)), opened: true);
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

        return Opens(read) is { } payload && Same(payload, type)
            ? new Convert(narrowed, ConvertKind.Unwrap, read, type)
            : new Copy(narrowed, Unclassed($"local: narrowed read of {Describe(read.Type)} as {Describe(type)}", type, narrowed, read.Type));
    }

    private Operand TextOfOptional(Operand value, IMistType payload, Expression origin, IMistType text)
    {
        var result = Temporary(text, origin);
        var place = new LocalPlace(origin, result);
        Emit(new Declare(origin, result, null));
        var present = Asked(origin, TestKind.IsPresent, value);
        var held = Scope(origin, () =>
        {
            var opened = Hold(new Convert(origin, ConvertKind.Unwrap, value, payload));
            Emit(new Store(origin, place, TypeClasses.Is(payload, WellKnownTypes.String) ? opened : Hold(new Convert(origin, ConvertKind.Text, opened, text))));
        });
        var nothing = new Constant(origin, WellKnownTypes.Void.Name, text, ConstantKind.SourceText);
        Emit(new Branch(origin, present, held, Scope(origin, () => Emit(new Store(origin, place, nothing)))));
        return new LocalValue(origin, result);
    }

    private Operation LowerCoalesce(CoalesceExpression coalesce)
    {
        var type = TypeOf(coalesce);
        var left = TypeOf(coalesce.Left);
        if(TypeParameterOccurrences.In(coalesce.Left.Type).Count > 0 && ClassOf(left) is TypeClass.Primitive or TypeClass.Reference or TypeClass.Value)
        {
            Decide("coalescing: the left side always holds a value for these type arguments");
            return Entering(coalesce.Left, type);
        }

        var subject = Value(coalesce.Left);
        if(Opens(subject) is not { } payload)
        {
            return new Copy(coalesce, Unclassed($"coalescing: over {Describe(left)}", type, coalesce, left));
        }

        var result = Temporary(type, coalesce);
        var place = new LocalPlace(coalesce, result);
        Emit(new Declare(coalesce, result, null));
        var present = Asked(coalesce, TestKind.IsPresent, subject);
        var held = Scope(coalesce, () =>
        {
            var opened = Hold(new Convert(coalesce, ConvertKind.Unwrap, subject, payload));
            Emit(new Store(coalesce, place, Converted(opened, payload, type, coalesce)));
        });
        var otherwise = Scope(coalesce.Right, () => Emit(new Store(coalesce, place, Hold(Entering(coalesce.Right, type)))));
        Emit(new Branch(coalesce, present, held, otherwise));
        return new Copy(coalesce, new LocalValue(coalesce, result));
    }

    private Operation LowerCoalescingAssignment(AssignmentExpression assignment)
    {
        var type = TypeOf(assignment);
        if(PlaceOf(assignment.Target) is not { } target)
        {
            return new Copy(assignment, Refused($"assignment: target {assignment.Target.GetType().Name}", type, assignment));
        }

        _ = Supported(target.Type, "assigned place");
        if(ClassOf(target.Type) != TypeClass.Optional)
        {
            return new Copy(assignment, Unclassed($"assignment: coalescing into {Describe(target.Type)}", type, assignment, target.Type));
        }

        var evaluated = new List<Evaluated> { Mark(target) };
        var before = Hold(new Read(assignment.Target, target));
        var after = Temporary(target.Type, assignment);
        var result = new LocalPlace(assignment, after);
        Emit(new Declare(assignment, after, null));
        var absent = Asked(assignment, TestKind.IsAbsent, before);
        var filled = Scope(assignment.Value, () =>
        {
            var value = Hold(Entering(assignment.Value, target.Type));
            var place = (Place)Settle(evaluated)[0];
            Emit(new Store(assignment, place, value));
            Wrote(place);
            Emit(new Store(assignment, result, value));
        });
        Emit(new Branch(assignment, absent, filled, Scope(assignment, () => Emit(new Store(assignment, result, before)))));
        if(OptionalUnionIsUnit(type))
        {
            return new Copy(assignment, new Constant(assignment, null, type, ConstantKind.Unit));
        }

        return Same(TypeClasses.Payload(target.Type)!, type)
            ? new Convert(assignment, ConvertKind.Unwrap, new LocalValue(assignment, after), type)
            : new Copy(assignment, Converted(new LocalValue(assignment, after), target.Type, type, assignment));
    }

    private IMistType Present(MemberAccessExpression access)
    {
        return Close(access.PresentType ?? access.Type);
    }

    private Operand Reached(Operand opened)
    {
        return ClassOf(opened.Type) == TypeClass.Value && opened is LocalValue read ? new LocalPlace(read.Origin, read.Local) : opened;
    }

    private Operation LowerConditionalRead(MemberAccessExpression access)
    {
        return WherePresent(access, access.Receiver, TypeOf(access), opened =>
        {
            if(PlaceOf(access, opened) is { } place)
            {
                return new Read(access, place);
            }

            return Getter(access, conditional: true) is var (property, receiver)
                ? LowerGetter(access, property, receiver, opened)
                : new Copy(access, Refused("access: conditional, of a member outside the supported places", Present(access), access));
        });
    }

    private Operation LowerConditionalCall(InvocationExpression call)
    {
        var access = (MemberAccessExpression)call.Receiver;
        return WherePresent(call, access.Receiver, TypeOf(call), opened =>
        {
            var declared = call.Method?.ReturnType ?? call.Type;
            if(TypeClasses.Unaliased(opened.Type) is ConstructedType closed)
            {
                declared = TypeSubstitution.ForReceiver(closed).Apply(declared, interner: null);
            }

            var yields = Close(declared);
            if(TypeParameterOccurrences.In(yields).Count > 0)
            {
                Refuse("call: conditional access to a member whose result the call's type arguments decide");
            }

            return LowerInvocation(call, opened, yields);
        });
    }

    private Operation WherePresent(Expression origin, Expression receiver, IMistType type, Func<Operand, Operation> present)
    {
        var stored = TypeClasses.Payload(TypeOf(receiver)) is { } inside && ClassOf(inside) == TypeClass.Value ? PlaceOf(receiver) : null;
        if(stored is not null)
        {
            _ = Supported(stored.Type, "receiver");
        }

        var subject = stored is null ? Value(receiver) : Hold(new Read(receiver, stored));
        if(Opens(subject) is not { } payload)
        {
            return new Copy(origin, Unclassed($"access: conditional through {Describe(subject.Type)}", type, origin, subject.Type));
        }

        var unit = OptionalUnionIsUnit(type);
        if(!unit && ClassOf(type) != TypeClass.Optional)
        {
            return new Copy(origin, Unclassed($"access: conditional that yields {Describe(type)}", type, origin, type));
        }

        var result = unit ? null : Temporary(type, origin);
        if(result is not null)
        {
            Emit(new Declare(origin, result, null));
        }

        var holds = Asked(origin, TestKind.IsPresent, subject);
        var held = Scope(origin, () =>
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
        });
        var otherwise = result is null ? null
            : Scope(origin, () => Emit(new Store(origin, new LocalPlace(origin, result), new Constant(origin, null, type, ConstantKind.Absent))));
        Emit(new Branch(origin, holds, held, otherwise));
        return new Copy(origin, result is null ? new Constant(origin, null, type, ConstantKind.Unit) : new LocalValue(origin, result));
    }
}