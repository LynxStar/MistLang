using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private sealed record Subject(Operand? Whole, IReadOnlyList<Operand> Parts, bool Varies, Observations? Reads = null);

    private List<LoweredLocal> bound = [];

    private bool varying;

    private IMistType Truth => facts.Truth;

    private Operation LowerIsPattern(IsPatternExpression test)
    {
        var subject = Subjected(test.Scrutinee);
        varying = subject.Varies;
        return new Copy(test, Matches(test.Pattern, subject));
    }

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

        LowerArms(selection, subject, 0, arm =>
        {
            if(result is null)
            {
                Discard(arm.Result);
                return;
            }

            var value = Hold(Entering(arm.Result, result.Type));
            Emit(new Store(arm, new LocalPlace(arm, result), value));
        });
        return new Copy(selection, result is null
            ? new Constant(selection, null, type, ConstantKind.Unit)
            : new LocalValue(selection, result));
    }

    private void LowerArms(SwitchExpression selection, Subject subject, int index, Action<SwitchArm> take)
    {
        var arms = facts.Content.Of(selection).Pattern!.Arms;
        if(index == arms.Length)
        {
            Emit(new Unreachable(selection));
            return;
        }

        if(index == 0)
        {
            subject = subject with { Reads = Observe(arms.Select(arm => arm.Pattern)) };
        }

        var arm = arms[index];
        var steps = facts.Content.Of(arm).Pattern!.Tests.Select<object, Func<Operand>>(test =>
            test is Pattern pattern ? () => Matches(pattern, subject) : () => Value((Expression)test)).ToList();

        var settled = closedTests;
        varying = subject.Varies;
        var matched = All(arm, steps, null);
        if(Holds(matched))
        {
            take(arm);
            return;
        }

        if(Fails(matched) && closedTests > settled)
        {
            LowerArms(selection, subject, index + 1, take);
            return;
        }

        Emit(new Branch(arm, matched, Scope(arm, () => take(arm)), Scope(arm, () => LowerArms(selection, subject, index + 1, take))));
    }

    private Subject Subjected(Expression scrutinee)
    {
        if(scrutinee is TupleLiteralExpression { UnionEntry: null } tuple && TypeClasses.Unaliased(TypeOf(tuple)) is ITupleType shape
            && shape.ElementTypes.Count == tuple.Elements.Count)
        {
            var parts = TupleInputs(tuple);
            return new Subject(null, parts, TypeParameterOccurrences.In(tuple.Type).Count > 0);
        }

        return new Subject(Snapshot(Value(scrutinee)), [], TypeParameterOccurrences.In(scrutinee.Type).Count > 0);
    }

    private Operand Matches(Pattern pattern, Subject subject)
    {
        if(subject.Whole is { } whole)
        {
            return Matches(pattern, whole, subject.Reads);
        }

        switch(pattern)
        {
            case CatchAllPattern { Binding: null }:
                return Answer(pattern, true);

            case TuplePattern { TestedType: null, OpenPack: null, CorrelatedInput: null, Constituent: null, MovesScrutinee: false, Binding: null } tuple
                when tuple.Elements.Count == subject.Parts.Count:
                var steps = new List<Func<Operand>>();
                foreach(var (i, element) in facts.Content.Of(tuple).Pattern!.Parts.Index())
                {
                    var part = subject.Parts[i];
                    var reads = subject.Reads?.Part(i);
                    steps.Add(() => Matches(element, part, reads));
                }

                return All(pattern, steps, null);

            default:
                throw new UnsupportedConstructException("pattern: one that needs a tuple written in place as a value");
        }
    }

    private Operand Matches(Pattern pattern, Operand subject, Observations? reads = null)
    {
        if(refusals is null)
        {
            return MatchValue(pattern, subject, reads);
        }

        try
        {
            return InspectNode(pattern, () => MatchValue(pattern, subject, reads));
        }
        catch(UnsupportedConstructException)
        {
            return Unavailable(pattern, Truth);
        }
    }

    private Operand MatchValue(Pattern pattern, Operand subject, Observations? reads)
    {
        if(pattern.IsFailed)
        {
            throw new UnsupportedConstructException("pattern: failed");
        }

        switch(pattern)
        {
            case CatchAllPattern caught:
                if(facts.Content.Match(caught, subject.Type).Local is { } binding)
                {
                    Bind(binding, subject, pattern);
                }

                return Answer(pattern, true);

            case ComparisonPattern comparison when ClassOf(subject.Type) == TypeClass.Optional && facts.Content.Match(comparison, subject.Type).Opens is { } payload:
                return WhenPresent(pattern, subject, payload, opened => Compared(comparison, opened));

            case ComparisonPattern comparison:
                return Compared(comparison, subject);

            case TypeTestPattern typed when Plain(typed):
                return Tested(typed, subject).Test;

            case NegatedPattern negated:
                var inner = Matches(negated.Operand, subject, reads);
                return inner is Constant { Value: bool known }
                    ? Answer(pattern, !known)
                    : Hold(new UnaryOperation(pattern, UnaryOperatorKind.LogicalNot, inner, Truth));

            case ConjunctionPattern conjunction when conjunction.UnionInput is null || ClassOf(subject.Type) == TypeClass.Union:
                return Conjoined(conjunction, subject, reads);

            case DisjunctionPattern disjunction:
                return Any(pattern, [.. facts.Content.Of(disjunction).Pattern!.Parts.Select<Pattern, Func<Operand>>(operand => () => Matches(operand, subject, reads))]);

            case PropertyPattern property when property.TypeTest is null || Plain(property.TypeTest):
                return Membered(property, subject, reads);

            case ListPattern list:
                return Listed(list, subject);

            case TuplePattern { TestedType: null, OpenPack: null, CorrelatedInput: null, Constituent: null, MovesScrutinee: false, Binding: null } tuple
                when TypeClasses.Unaliased(subject.Type) is ITupleType shape && tuple.Elements.Count == shape.ElementTypes.Count:
                var tests = new List<Func<Operand>>();
                foreach(var (index, part) in facts.Content.Of(tuple).Pattern!.Parts.Index())
                {
                    tests.Add(() => Matches(part, Hold(Projection(pattern, subject, index)), reads?.Part(index)));
                }

                return All(pattern, tests, null);

            case TuplePattern:
                throw new UnsupportedConstructException("pattern: tuple over a tuple value");

            case TypeTestPattern { MovesScrutinee: true }:
                throw new UnsupportedConstructException("pattern: moving an owned scrutinee");

            case TypeTestPattern:
                throw new UnsupportedConstructException("pattern: type test through a union, a refinement or dependent captures");

            default:
                throw new UnsupportedConstructException($"pattern: {pattern.GetType().Name}");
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
        return typed is { TupleSlotConstituents.Count: 0, MovesScrutinee: false };
    }

    private void Bind(LocalVariable binding, Operand value, object origin)
    {
        if(binding.IsDiscard)
        {
            return;
        }

        if(Owned(Close(binding.Type)) && ClassOf(Close(binding.Type)) != TypeClass.Reference)
        {
            throw new UnsupportedConstructException("pattern: binding of an owned value");
        }

        var local = LocalOf(binding);
        if(!bound.Contains(local))
        {
            bound.Add(local);
        }

        var place = new LocalPlace(origin, local);
        Emit(new Store(origin, place, Converted(value, value.Type, local.Type, origin)));
    }

    private Operand Compared(ComparisonPattern comparison, Operand subject)
    {
        var limit = comparison.Bound;
        var kind = comparison.Kind switch
        {
            ComparisonKind.LessThan => BinaryOperatorKind.LessThan,
            ComparisonKind.GreaterThan => BinaryOperatorKind.GreaterThan,
            ComparisonKind.LessThanOrEqual => BinaryOperatorKind.LessThanOrEqual,
            ComparisonKind.GreaterThanOrEqual => BinaryOperatorKind.GreaterThanOrEqual,
            _ => BinaryOperatorKind.Equal,
        };

        if(EnumFacts.Compare(subject.Type, TypeOf(limit), kind, comparison) is { } mode)
        {
            return Hold(EnumCompare(comparison, mode, kind, subject, Value(limit)));
        }

        var ordered = TypeClasses.IsNumber(subject.Type) || TypeClasses.Is(subject.Type, WellKnownTypes.Char);
        if(!TypeClasses.IsPrimitive(subject.Type) || !TypeClasses.IsPrimitive(TypeOf(limit)) || (comparison.Kind != ComparisonKind.Equal && !ordered))
        {
            throw new UnsupportedConstructException($"pattern: comparison of {Describe(subject.Type)} with {Describe(TypeOf(limit))}");
        }

        var against = Hold(Entering(limit, subject.Type));
        return Hold(new BinaryOperation(comparison, kind, subject, against, Truth));
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) Tested(TypeTestPattern typed, Operand subject)
    {
        var match = facts.Content.Match(typed, subject.Type);
        if(typed.Refinement is { } predicate)
        {
            var (guard, route) = TestedCore(typed, subject, match with { Binding = null }, opened: false);
            var value = subject;
            var test = All(typed, [() => guard, () =>
            {
                value = route is null ? subject : Along(route, subject, typed);
                return Matches(predicate, value, null);
            }], match.Local is { } binding ? () => Bind(binding, value, typed) : null);
            return (test, route);
        }

        return TestedCore(typed, subject, match, opened: false);
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) TestedCore(
        TypeTestPattern typed, Operand subject, PatternSuccess match, bool opened)
    {
        if(facts.Content.SlotTests(subject.Type, match.Target) is { } tests)
        {
            ReadCaptures(facts.Content.Of(typed));
            return (TestSlots(typed, subject, tests, match.Local), null);
        }

        if(typed.Captures.Count > 0)
        {
            throw new UnsupportedConstructException("pattern: type test through a union, a refinement or dependent captures");
        }

        var target = facts.Values.Canonical(match.Target);
        switch(ClassOf(subject.Type))
        {
            case TypeClass.Optional:
            case TypeClass.Union:
                return TestedComposite(typed, subject, target, match);

            case TypeClass.Unsupported when TypeClasses.Constituents(subject.Type).Count > 0:
                throw new UnsupportedConstructException($"pattern: unsupported {Describe(subject.Type)}");

            case var _ when !opened && (typed.TestsAbsence || (typed.UnionInput is { } written && TypeParameterOccurrences.In(written).Count == 0)):
                throw new UnsupportedConstructException($"pattern: type test through an optional or a union the value is not, {Describe(subject.Type)}");
        }

        var varies = varying || TypeParameterOccurrences.In(typed.NarrowedType).Count > 0;
        var known = ConversionFacts.KnownTest(subject.Type, target, varies);
        if(known == true && ConversionFacts.RequiredLength(target) is { } length)
        {
            var exact = LengthIs(typed, subject, length);
            if(match.Local is { IsDiscard: false } sized)
            {
                Emit(new Branch(typed, exact, Scope(typed, () => Bind(sized, subject, typed)), null));
            }

            return (exact, null);
        }

        if(known == true)
        {
            if(match.Local is { } same)
            {
                Bind(same, subject, typed);
            }

            if(varies)
            {
                closedTests++;
            }

            return (Answer(typed, true), null);
        }

        if(known == false)
        {
            closedTests++;
            return (Answer(typed, false), null);
        }

        if(TypeClasses.Unaliased(subject.Type) is UnknownType || EnumFacts.TestsBox(subject.Type, target))
        {
            var holds = RuntimeTest(typed, subject, target);
            if(match.Local is { IsDiscard: false } found)
            {
                Emit(new Branch(typed, holds, Scope(typed, () => Bind(found, Hold(new Convert(typed, ConvertKind.Take, subject, target)), typed)), null));
            }

            return (holds, [(ConvertKind.Take, target)]);
        }

        if(ClassOf(subject.Type) != TypeClass.Reference || TypeClasses.Declaration(subject.Type) is not (ClassType or AbstractType)
            || TypeClasses.Declaration(target) is not ClassType || ClassOf(target) != TypeClass.Reference || Supported(target, "tested type") != TypeClass.Reference)
        {
            throw new UnsupportedConstructException($"pattern: type test from {Describe(subject.Type)} to {Describe(target)}");
        }

        var test = Hold(new Test(typed, TestKind.IsType, subject, target, Truth));
        if(match.Local is { IsDiscard: false } binding)
        {
            Emit(new Branch(typed, test, Scope(typed, () => Bind(binding, Hold(new Convert(typed, ConvertKind.Narrow, subject, target)), typed)), null));
        }

        return (test, [(ConvertKind.Narrow, target)]);
    }

    private Operand Conjoined(ConjunctionPattern conjunction, Operand subject, Observations? reads)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<Operand>>();
        foreach(var operand in facts.Content.Of(conjunction).Pattern!.Parts)
        {
            steps.Add(() =>
            {
                held = Narrowed(held, ref proved, operand);
                if(operand is TypeTestPattern typed && Plain(typed))
                {
                    (var test, proved) = Tested(typed, held);
                    return test;
                }

                return Matches(operand, held, reads);
            });
        }

        return All(conjunction, steps, null);
    }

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

    private Operand Membered(PropertyPattern property, Operand subject, Observations? reads)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<Operand>>();
        var match = facts.Content.Match(property, subject.Type);
        foreach(var action in facts.Content.Of(property).Pattern!.Tests)
        {
            switch(action)
            {
                case TypeTestPattern typed:
                    steps.Add(() =>
                    {
                        (var test, proved) = Tested(typed, held);
                        return test;
                    });
                    break;
                case PropertyPattern when ClassOf(subject.Type) == TypeClass.Optional && match.Opens is { } payload:
                    steps.Add(() =>
                    {
                        proved = [(ConvertKind.Unwrap, payload)];
                        return Hold(new Test(property, TestKind.IsPresent, held, null, Truth));
                    });
                    break;
                case PropertySubpattern sub:
                    steps.Add(() =>
                    {
                        held = Narrowed(held, ref proved, sub);
                        var path = reads?.Member(sub);
                        var member = Observed(sub, held, path);
                        return Matches(sub.Pattern, member, path?.Children);
                    });
                    break;
            }
        }

        return All(property, steps, match.Local is { } binding
            ? () => Bind(binding, Narrowed(held, ref proved, property), property)
            : null);
    }

    private Operand? MemberOf(PropertySubpattern sub, Operand held)
    {
        var (member, declaring) = sub.Member switch
        {
            FieldResult { BaseConstructions.Count: 0 } found => (found.Field, found.Field.DeclaringType),
            PropertyResult { BaseConstructions.Count: 0 } found => (found.Property, found.Property.DeclaringType),
            _ => (new object(), (MemberType?)null),
        };

        if(ResultTypes.IsPayload(sub.Member))
        {
            return Hold(new Convert(sub, ConvertKind.ResultValue, held, Close(sub.MemberType)));
        }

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

        if(ProgramFacts.Stored(member))
        {
            return Hold(new Read(sub, new MemberPlace(sub, holder, member, type)));
        }

        return facts.Content.Getter(sub) is { } property && ProgramFacts.Runs(property) ? Hold(GetterCall(sub, property, holder, type)) : null;
    }

    private Operand All(object origin, List<Func<Operand>> steps, Action? matched)
    {
        var index = 0;
        Operand? test = null;
        while(index < steps.Count && test is null)
        {
            var settled = closedTests;
            var next = steps[index++]();
            test = Holds(next) ? null : next;
            if(Fails(next) && closedTests > settled)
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