using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Lowering;

/// <summary>
/// Patterns become what they ask: a test per question, a store per binding and a branch wherever a later question may
/// only be asked once an earlier one held. Nothing of a pattern is left for a printer to interpret.
/// </summary>
internal sealed partial class BodyLowering
{
    /// <summary>
    /// What a pattern is matched against, evaluated once: one value, or the elements of a tuple written in place, which
    /// never has to exist as a tuple.
    /// </summary>
    private sealed record Subject(Operand? Whole, IReadOnlyList<Operand> Parts, bool Varies);

    private List<LoweredLocal> bound = [];

    private bool varying;

    private IMistType Truth => facts.Truth ?? method.ReturnType;

    private Operation LowerIsPattern(IsPatternExpression test)
    {
        var subject = Subjected(test.Scrutinee);
        varying = subject.Varies;
        return new Copy(test, Matches(test.Pattern, subject));
    }

    /// <summary>
    /// The arms are tried in the order written. Each is a branch on its test with the rest of the arms in the other
    /// side, and the arm that is taken assigns the result once.
    /// </summary>
    private Operation LowerSwitch(SwitchExpression selection)
    {
        var subject = Subjected(selection.Scrutinee);
        var type = TypeOf(selection);
        LoweredLocal? result = null;
        if(!OptionalUnionIsUnit(type))
        {
            result = Temporary(type, selection);
            Emit(new Declare(selection, result, null));
        }

        LowerArms(selection, subject, 0, result);
        return new Copy(selection, result is null
            ? new Constant(selection, null, type, ConstantKind.Unit)
            : new LocalValue(selection, result));
    }

    private void LowerArms(SwitchExpression selection, Subject subject, int index, LoweredLocal? result)
    {
        if(index == selection.Arms.Count)
        {
            Emit(new Unreachable(selection));
            return;
        }

        var arm = selection.Arms[index];
        var steps = new List<Func<Operand>> { () => Matches(arm.Pattern, subject) };
        if(arm.Guard is { } guard)
        {
            steps.Add(() => Value(guard));
        }

        var settled = decided.Count;
        varying = subject.Varies;
        var matched = All(arm, steps, null);
        if(Holds(matched))
        {
            take();
            return;
        }

        if(Fails(matched) && decided.Count > settled)
        {
            // The arm is written for other type arguments. Its result need not make sense for these, so it is not lowered.
            Decide("arm: left out, its test cannot hold for these type arguments");
            LowerArms(selection, subject, index + 1, result);
            return;
        }

        Emit(new Branch(arm, matched, Scope(arm, take), Scope(arm, () => LowerArms(selection, subject, index + 1, result))));

        void take()
        {
            if(result is null)
            {
                Discard(arm.Result);
                return;
            }

            var value = Hold(Entering(arm.Result, result.Type));
            Emit(new Store(arm, new LocalPlace(arm, result), value));
        }
    }

    private Subject Subjected(Expression scrutinee)
    {
        if(facts.Truth is null)
        {
            Refuse("pattern: no boolean type at hand");
        }

        if(scrutinee is TupleLiteralExpression { UnionEntry: null } tuple && TypeClasses.Unaliased(TypeOf(tuple)) is ITupleType shape
            && shape.ElementTypes.Count == tuple.Elements.Count)
        {
            var parts = new List<Operand>();
            for(var i = 0; i < tuple.Elements.Count; i++)
            {
                parts.Add(Fixed(Hold(Entering(tuple.Elements[i], shape.ElementTypes[i])), tuple.Elements[i]));
            }

            return new Subject(null, parts, TypeParameterOccurrences.In(tuple.Type).Count > 0);
        }

        return new Subject(Fixed(Value(scrutinee), scrutinee), [], TypeParameterOccurrences.In(scrutinee.Type).Count > 0);
    }

    /// <summary>
    /// A subject is read many times and evaluated once, so a local's value is taken now: a guard between two tests may
    /// write the local.
    /// </summary>
    private Operand Fixed(Operand value, object origin)
    {
        if(value is not LocalValue { Local.IsTemporary: false })
        {
            return value;
        }

        var taken = Temporary(value.Type, origin);
        Emit(new Declare(origin, taken, new Copy(origin, value)));
        return new LocalValue(origin, taken);
    }

    private Operand Matches(Pattern pattern, Subject subject)
    {
        if(subject.Whole is { } whole)
        {
            return Matches(pattern, whole);
        }

        switch(pattern)
        {
            case CatchAllPattern { Binding: null }:
                return Answer(pattern, true);

            case TuplePattern { TestedType: null, OpenPack: null, CorrelatedInput: null, Constituent: null, MovesScrutinee: false, Binding: null } tuple
                when tuple.Elements.Count == subject.Parts.Count:
                var steps = new List<Func<Operand>>();
                for(var i = 0; i < tuple.Elements.Count; i++)
                {
                    var (element, part) = (tuple.Elements[i], subject.Parts[i]);
                    steps.Add(() => Matches(element, part));
                }

                return All(pattern, steps, null);

            default:
                return Refused("pattern: one that needs a tuple written in place as a value", Truth, pattern);
        }
    }

    /// <summary>
    /// An operand that is true when the value matches. Bindings of the pattern are stored on the way, each where its
    /// part of the pattern is known to hold.
    /// </summary>
    private Operand Matches(Pattern pattern, Operand subject)
    {
        if(pattern.IsFailed)
        {
            return Refused("pattern: failed", Truth, pattern);
        }

        switch(pattern)
        {
            case CatchAllPattern caught:
                if(caught.Binding is { } binding)
                {
                    Bind(binding, subject, pattern);
                }

                return Answer(pattern, true);

            case ComparisonPattern comparison when Opens(subject) is { } payload:
                return WhenPresent(pattern, subject, payload, opened => Compared(comparison, opened));

            case ComparisonPattern comparison:
                return Compared(comparison, subject);

            case TypeTestPattern typed when Plain(typed):
                return Tested(typed, subject).Test;

            case NegatedPattern negated:
                var inner = Matches(negated.Operand, subject);
                return inner is Constant { Value: bool known }
                    ? Answer(pattern, !known)
                    : Hold(new UnaryOperation(pattern, UnaryOperatorKind.LogicalNot, inner, Truth));

            case ConjunctionPattern conjunction when conjunction.UnionInput is null || ClassOf(subject.Type) == TypeClass.Union:
                return Conjoined(conjunction, subject);

            case DisjunctionPattern disjunction:
                return Any(pattern, [.. disjunction.Operands.Select<Pattern, Func<Operand>>(operand => () => Matches(operand, subject))]);

            case PropertyPattern property when property.TypeTest is null || Plain(property.TypeTest):
                return Membered(property, subject);

            case TuplePattern:
                return Refused("pattern: tuple over a tuple value", Truth, pattern);

            case TypeTestPattern typed:
                return Refused(typed switch
                {
                    { Refinement: not null } => "pattern: type test of a refinement",
                    { Captures.Count: > 0 } => "pattern: type test with dependent captures",
                    { MovesScrutinee: true } => "pattern: type test that moves its subject",
                    _ => "pattern: type test of a tuple inside a union",
                }, Truth, pattern);

            default:
                return Refused($"pattern: {pattern.GetType().Name}", Truth, pattern);
        }
    }

    private Constant Answer(object? origin, bool value)
    {
        return new Constant(origin, value, Truth);
    }

    private static bool Holds(Operand test)
    {
        return test is Constant { Value: true };
    }

    private static bool Fails(Operand test)
    {
        return test is Constant { Value: false };
    }

    private static bool Plain(TypeTestPattern typed)
    {
        return typed is { Refinement: null, Captures.Count: 0, TupleSlotConstituents.Count: 0, MovesScrutinee: false };
    }

    private void Bind(LocalVariable binding, Operand value, object origin)
    {
        if(binding.IsDiscard)
        {
            return;
        }

        if(Owned(Close(binding.Type)))
        {
            Refuse("pattern: binding of an owned value");
        }

        var local = LocalOf(binding);
        if(!bound.Contains(local))
        {
            bound.Add(local);
        }

        var place = new LocalPlace(origin, local);
        Emit(new Store(origin, place, Converted(value, value.Type, local.Type, origin)));
        Wrote(place);
    }

    private Operand Compared(ComparisonPattern comparison, Operand subject)
    {
        var limit = comparison.Bound;
        var ordered = TypeClasses.IsNumber(subject.Type) || TypeClasses.Is(subject.Type, WellKnownTypes.Char);
        if(!TypeClasses.IsPrimitive(subject.Type) || !TypeClasses.IsPrimitive(TypeOf(limit)) || (comparison.Kind != ComparisonKind.Equal && !ordered))
        {
            return Unclassed($"pattern: comparison of {Describe(subject.Type)} with {Describe(TypeOf(limit))}", Truth, comparison, subject.Type);
        }

        var kind = comparison.Kind switch
        {
            ComparisonKind.LessThan => BinaryOperatorKind.LessThan,
            ComparisonKind.GreaterThan => BinaryOperatorKind.GreaterThan,
            ComparisonKind.LessThanOrEqual => BinaryOperatorKind.LessThanOrEqual,
            ComparisonKind.GreaterThanOrEqual => BinaryOperatorKind.GreaterThanOrEqual,
            _ => BinaryOperatorKind.Equal,
        };

        var against = Converted(Value(limit), TypeOf(limit), subject.Type, comparison);
        return Hold(new BinaryOperation(comparison, kind, subject, against, Truth));
    }

    /// <summary>
    /// A type test answers at once when every value of the subject's type is of the tested one. Otherwise it is a
    /// question asked of the running value, and what it proved is handed back for whoever reads the value next.
    /// </summary>
    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) Tested(TypeTestPattern typed, Operand subject, bool opened = false)
    {
        var target = Close(typed.NarrowedType);
        switch(ClassOf(subject.Type))
        {
            case TypeClass.Optional:
                return TestedOptional(typed, subject, target);

            case TypeClass.Union:
                return TestedUnion(typed, subject, target);

            case TypeClass.Unsupported when TypeClasses.Constituents(subject.Type).Count > 0:
                return (Unclassed("", Truth, typed, subject.Type), null);

            case var _ when !opened && (typed.TestsAbsence || (typed.UnionInput is { } written && TypeParameterOccurrences.In(written).Count == 0)):
                return (Refused($"pattern: type test through an optional or a union the value is not, {Describe(subject.Type)}", Truth, typed), null);
        }

        var varies = varying || TypeParameterOccurrences.In(typed.NarrowedType).Count > 0;
        if(Conversion(subject.Type, target) is ConvertKind.Retype or ConvertKind.Upcast)
        {
            if(typed.Binding is { } same)
            {
                Bind(same, subject, typed);
            }

            if(varies)
            {
                Decide("test: always holds for these type arguments");
            }

            return (Answer(typed, true), null);
        }

        if(varies && ClassOf(subject.Type) is TypeClass.Primitive or TypeClass.Value && ClassOf(target) is TypeClass.Primitive or TypeClass.Value)
        {
            Decide("test: cannot hold for these type arguments");
            return (Answer(typed, false), null);
        }

        if(ClassOf(subject.Type) != TypeClass.Reference || TypeClasses.Declaration(subject.Type) is not (ClassType or AbstractType)
            || TypeClasses.Declaration(target) is not ClassType || ClassOf(target) != TypeClass.Reference || Supported(target, "tested type") != TypeClass.Reference)
        {
            return (Refused($"pattern: type test from {Describe(subject.Type)} to {Describe(target)}", Truth, typed), null);
        }

        var test = Hold(new Test(typed, TestKind.IsType, subject, target, Truth));
        if(typed.Binding is { IsDiscard: false } binding)
        {
            Emit(new Branch(typed, test, Scope(typed, () => Bind(binding, Hold(new Convert(typed, ConvertKind.Narrow, subject, target)), typed)), null));
        }

        return (test, [(ConvertKind.Narrow, target)]);
    }

    private Operand Conjoined(ConjunctionPattern conjunction, Operand subject)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<Operand>>();
        foreach(var operand in conjunction.Operands)
        {
            steps.Add(() =>
            {
                held = Narrowed(held, ref proved, operand);
                if(operand is TypeTestPattern typed && Plain(typed))
                {
                    (var test, proved) = Tested(typed, held);
                    return test;
                }

                return Matches(operand, held);
            });
        }

        return All(conjunction, steps, null);
    }

    /// <summary>
    /// The value as the type an earlier test proved, taken where that test is known to have held.
    /// </summary>
    private Operand Narrowed(Operand held, ref List<(ConvertKind Kind, IMistType To)>? proved, object origin)
    {
        if(proved is null)
        {
            return held;
        }

        var narrowed = Along(proved, held, origin);
        proved = null;
        return narrowed;
    }

    private Operand Membered(PropertyPattern property, Operand subject)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<Operand>>();
        if(property.TypeTest is { } typed)
        {
            steps.Add(() =>
            {
                (var test, proved) = Tested(typed, held);
                return test;
            });
        }
        else if(Opens(subject) is { } payload)
        {
            steps.Add(() =>
            {
                proved = [(ConvertKind.Unwrap, payload)];
                return Hold(new Test(property, TestKind.IsPresent, held, null, Truth));
            });
        }

        foreach(var sub in property.Subpatterns)
        {
            steps.Add(() =>
            {
                held = Narrowed(held, ref proved, sub);
                return MemberOf(sub, held) is { } member
                    ? Matches(sub.Pattern, member)
                    : Refused("pattern: member outside the supported places", Truth, sub);
            });
        }

        return All(property, steps, () =>
        {
            held = Narrowed(held, ref proved, property);
            if(property.Binding is { } binding)
            {
                Bind(binding, held, property);
            }
        });
    }

    /// <summary>
    /// The value a member pattern looks at: a read of storage, or a run of the getter where the holder is a reference.
    /// </summary>
    private Operand? MemberOf(PropertySubpattern sub, Operand held)
    {
        var (member, declaring) = sub.Member switch
        {
            FieldResult { BaseConstructions.Count: 0 } found => (found.Field, found.Field.DeclaringType),
            PropertyResult { BaseConstructions.Count: 0 } found => (found.Property, found.Property.DeclaringType),
            _ => (new object(), (MemberType?)null),
        };

        if(sub.IsMemberFailed || declaring is null || Static(member) || !Declares(held.Type, declaring)
            || !(Same(declaring, TypeClasses.Declaration(held.Type)) || ConversionRelation.Inherits(TypeClasses.Unaliased(held.Type), declaring)))
        {
            return null;
        }

        var type = Close(sub.MemberType);
        _ = Supported(type, "value");
        var copied = ClassOf(held.Type) == TypeClass.Value;
        var holder = copied ? held is LocalValue read ? new LocalPlace(sub, read.Local) : null : held;
        if(holder is null)
        {
            return null;
        }

        if(Stored(member))
        {
            return Hold(new Read(sub, new MemberPlace(sub, holder, member, type)));
        }

        // A getter of a value type could write the copy the pattern holds rather than the storage the program named.
        return !copied && member is Property property && Runs(property) ? Hold(new GetProperty(sub, property, holder, type)) : null;
    }

    /// <summary>
    /// True when every step is, asking each only after the ones before it held. <paramref name="matched"/> runs where
    /// all of them did.
    /// </summary>
    private Operand All(object origin, List<Func<Operand>> steps, Action? matched)
    {
        var index = 0;
        Operand? test = null;
        while(index < steps.Count && test is null)
        {
            var settled = decided.Count;
            var next = steps[index++]();
            test = Holds(next) ? null : next;
            if(Fails(next) && decided.Count > settled)
            {
                return next;
            }
        }

        if(test is null)
        {
            matched?.Invoke();
            return Answer(origin, true);
        }

        if(index == steps.Count && matched is null)
        {
            return test;
        }

        var result = Temporary(Truth, origin);
        Emit(new Declare(origin, result, null));
        var place = new LocalPlace(origin, result);
        var held = Scope(origin, () => Emit(new Store(origin, place, All(origin, steps[index..], matched))));
        var failed = Scope(origin, () => Emit(new Store(origin, place, Answer(origin, false))));
        Emit(new Branch(origin, test, held, failed));
        return new LocalValue(origin, result);
    }

    /// <summary>
    /// True when some step is, asking each only after the ones before it failed.
    /// </summary>
    private Operand Any(object origin, List<Func<Operand>> steps)
    {
        if(steps.Count == 0)
        {
            return Answer(origin, false);
        }

        var test = steps[0]();
        if(steps.Count == 1 || Holds(test))
        {
            return test;
        }

        var result = Temporary(Truth, origin);
        Emit(new Declare(origin, result, null));
        var place = new LocalPlace(origin, result);
        var held = Scope(origin, () => Emit(new Store(origin, place, Answer(origin, true))));
        var failed = Scope(origin, () => Emit(new Store(origin, place, Any(origin, steps[1..]))));
        Emit(new Branch(origin, test, held, failed));
        return new LocalValue(origin, result);
    }
}