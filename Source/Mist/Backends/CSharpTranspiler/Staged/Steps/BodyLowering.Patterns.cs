using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Convert = Mist.Backends.CSharpTranspiler.Staged.Data.Convert;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    internal sealed record LoanSubject(Operand Value, LoweredLocal Source, IReadOnlyList<IMistType> Parts);

    private sealed record Subject(Operand? Whole, IReadOnlyList<Operand> Parts, bool Varies, Observations? Reads = null, LoanSubject? Loan = null);

    private IMistType Truth => facts.Truth;

    private Operation LowerIsPattern(StepScope frame, IsPatternExpression test)
    {
        var subject = Subjected(frame, test.Scrutinee);
        return new Copy(test, Matches(frame with { Varying = subject.Varies }, test.Pattern, subject));
    }

    private Operation LowerSwitch(StepScope frame, SwitchExpression selection)
    {
        var subject = Subjected(frame, selection.Scrutinee);
        var type = TypeOf(selection);
        LoweredLocal? result = null;
        if(!OptionalUnionIsUnit(type))
        {
            result = Temporary(type, selection);
            Emit(new Declare(selection, result, null));
        }

        LowerArms(frame, selection, subject, 0, arm =>
        {
            if(result is null)
            {
                Discard(frame, arm.Result);
                return;
            }

            var value = Hold(Entering(frame, arm.Result, result.Type));
            Emit(new Store(arm, new LocalPlace(arm, result), value));
        });
        return new Copy(selection, result is null
            ? new Constant(selection, null, type, ConstantKind.Unit)
            : new LocalValue(selection, result));
    }

    private void LowerArms(StepScope frame, SwitchExpression selection, Subject subject, int index, Action<SwitchArm> take)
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
        var steps = facts.Content.Of(arm).Pattern!.Tests.Select<object, Func<StepScope, Operand>>(test =>
            test is Pattern pattern ? nested => Matches(nested, pattern, subject) : nested => Value(nested, (Expression)test)).ToList();

        var matching = frame with { Varying = subject.Varies };
        var (matched, closed) = matching.Evaluate(nested => All(nested, arm, steps, null));
        if(Holds(matched))
        {
            take(arm);
            return;
        }

        if(Fails(matched) && closed)
        {
            LowerArms(frame, selection, subject, index + 1, take);
            return;
        }

        Emit(new Branch(arm, matched, Scope(arm, () => take(arm)), Scope(arm, () => LowerArms(frame, selection, subject, index + 1, take))));
    }

    private Subject Subjected(StepScope frame, Expression scrutinee)
    {
        if(scrutinee is TupleLiteralExpression { UnionEntry: null } tuple && TypeClasses.Unaliased(TypeOf(tuple)) is ITupleType shape
            && shape.ElementTypes.Count == tuple.Elements.Count)
        {
            var parts = TupleInputs(frame, tuple);
            return new Subject(null, parts, TypeParameterOccurrences.In(tuple.Type).Count > 0);
        }

        var read = Value(frame, scrutinee);
        var saved = Snapshot(read);
        var loan = read is LocalValue { Local: { Origin: Parameter parameter } local }
            && ProgramFacts.LentParts(parameter, local.Type) is { Count: > 0 } alternatives ? new LoanSubject(saved, local, alternatives) : null;
        return new Subject(saved, [], TypeParameterOccurrences.In(scrutinee.Type).Count > 0, Loan: loan);
    }

    private Operand Matches(StepScope frame, Pattern pattern, Subject subject)
    {
        if(subject.Whole is { } whole)
        {
            return Matches(frame with { Loan = subject.Loan }, pattern, whole, subject.Reads);
        }

        switch(pattern)
        {
            case CatchAllPattern { Binding: null }:
                return Answer(pattern, true);

            case TuplePattern { TestedType: null, OpenPack: null, CorrelatedInput: null, Constituent: null, MovesScrutinee: false, Binding: null } tuple
                when tuple.Elements.Count == subject.Parts.Count:
                var steps = new List<Func<StepScope, Operand>>();
                foreach(var (i, element) in facts.Content.Of(tuple).Pattern!.Parts.Index())
                {
                    var part = subject.Parts[i];
                    var reads = subject.Reads?.Part(i);
                    steps.Add(nested => Matches(nested, element, part, reads));
                }

                return All(frame, pattern, steps, null);

            default:
                throw new UnsupportedConstructException("pattern: one that needs a tuple written in place as a value");
        }
    }

    private Operand Matches(StepScope frame, Pattern pattern, Operand subject, Observations? reads = null)
    {
        if(refusals is null)
        {
            return MatchValue(frame, pattern, subject, reads);
        }

        try
        {
            return InspectNode(frame, pattern, () => MatchValue(frame, pattern, subject, reads));
        }
        catch(UnsupportedConstructException)
        {
            return Unavailable(pattern, Truth);
        }
    }

    private Operand MatchValue(StepScope frame, Pattern pattern, Operand subject, Observations? reads)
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
                    Bind(frame, binding, subject, pattern);
                }

                return Answer(pattern, true);

            case ComparisonPattern comparison when ClassOf(subject.Type) == TypeClass.Optional && facts.Content.Match(comparison, subject.Type).Opens is { } payload:
                return WhenPresent(frame, pattern, subject, payload, (nested, opened) => Compared(nested, comparison, opened));

            case ComparisonPattern comparison:
                return Compared(frame, comparison, subject);

            case TypeTestPattern typed when Plain(typed):
                return Tested(frame, typed, subject).Test;

            case NegatedPattern negated:
                var inner = Matches(frame, negated.Operand, subject, reads);
                return inner is Constant { Value: bool known }
                    ? Answer(pattern, !known)
                    : Hold(new UnaryOperation(pattern, UnaryOperatorKind.LogicalNot, inner, Truth));

            case ConjunctionPattern conjunction when conjunction.UnionInput is null || ClassOf(subject.Type) == TypeClass.Union:
                return Conjoined(frame, conjunction, subject, reads);

            case DisjunctionPattern disjunction:
                return Any(pattern, [.. facts.Content.Of(disjunction).Pattern!.Parts.Select<Pattern, Func<Operand>>(operand => () => Matches(frame, operand, subject, reads))]);

            case PropertyPattern property when property.TypeTest is null || Plain(property.TypeTest):
                return Membered(frame, property, subject, reads);

            case ListPattern list:
                return Listed(frame, list, subject);

            case TuplePattern { TestedType: null, OpenPack: null, CorrelatedInput: null, Constituent: null, MovesScrutinee: false, Binding: null } tuple
                when TypeClasses.Unaliased(subject.Type) is ITupleType shape && tuple.Elements.Count == shape.ElementTypes.Count:
                var tests = new List<Func<StepScope, Operand>>();
                foreach(var (index, part) in facts.Content.Of(tuple).Pattern!.Parts.Index())
                {
                    tests.Add(nested => Matches(nested, part, Hold(Projection(pattern, subject, index)), reads?.Part(index)));
                }

                return All(frame, pattern, tests, null);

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

    private void Bind(StepScope frame, LocalVariable binding, Operand value, object origin)
    {
        if(binding.IsDiscard)
        {
            return;
        }

        if(value is MemberPlace { Member: LentPart })
        {
            var alias = new LoweredLocal(binding.Name, value.Type, LoweredLocalKind.Declared, binding)
            {
                Passing = ArgumentPassing.Reference,
                Scoped = true,
            };
            locals[binding] = alias;
            frame.Bindings.Add(alias);
            Emit(new Store(origin, new LocalPlace(origin, alias), value) { Rebind = true });
            return;
        }

        if(Owned(Close(binding.Type)) && ClassOf(Close(binding.Type)) != TypeClass.Reference && duties.EndsYield(Close(binding.Type)))
        {
            throw new UnsupportedConstructException("pattern: binding of an owned value");
        }

        var local = LocalOf(binding);
        if(!frame.Bindings.Contains(local))
        {
            frame.Bindings.Add(local);
        }

        var place = new LocalPlace(origin, local);
        Emit(new Store(origin, place, Converted(value, value.Type, local.Type, origin)));
    }

    private Operand Compared(StepScope frame, ComparisonPattern comparison, Operand subject)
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
            return Hold(EnumCompare(comparison, mode, kind, subject, Value(frame, limit)));
        }

        var ordered = TypeClasses.IsNumber(subject.Type) || TypeClasses.Is(subject.Type, WellKnownTypes.Char);
        if(!TypeClasses.IsPrimitive(subject.Type) || !TypeClasses.IsPrimitive(TypeOf(limit)) || (comparison.Kind != ComparisonKind.Equal && !ordered))
        {
            throw new UnsupportedConstructException($"pattern: comparison of {Describe(subject.Type)} with {Describe(TypeOf(limit))}");
        }

        var against = Hold(Entering(frame, limit, subject.Type));
        return Hold(new BinaryOperation(comparison, kind, subject, against, Truth));
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) Tested(StepScope frame, TypeTestPattern typed, Operand subject)
    {
        var match = facts.Content.Match(typed, subject.Type);
        if(typed.Refinement is { } predicate)
        {
            var (guard, route) = TestedCore(frame, typed, subject, match with { Binding = null }, opened: false);
            var value = subject;
            var test = All(frame, typed, [_ => guard, nested =>
            {
                value = route is null ? subject : Along(route, subject, typed);
                return Matches(nested, predicate, value, null);
            }], match.Local is { } binding ? () => Bind(frame, binding, value, typed) : null);
            return (test, route);
        }

        return TestedCore(frame, typed, subject, match, opened: false);
    }

    private (Operand Test, List<(ConvertKind Kind, IMistType To)>? Narrows) TestedCore(StepScope frame,
        TypeTestPattern typed, Operand subject, PatternSuccess match, bool opened)
    {
        if(facts.Content.SlotTests(subject.Type, match.Target) is { } tests)
        {
            ReadCaptures(frame, facts.Content.Of(typed));
            return (TestSlots(frame, typed, subject, tests, match.Local), null);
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
                return TestedComposite(frame, typed, subject, target, match);

            case TypeClass.Unsupported when TypeClasses.Constituents(subject.Type).Count > 0:
                throw new UnsupportedConstructException($"pattern: unsupported {Describe(subject.Type)}");

            case var _ when !opened && (typed.TestsAbsence || (typed.UnionInput is { } written && TypeParameterOccurrences.In(written).Count == 0)):
                throw new UnsupportedConstructException($"pattern: type test through an optional or a union the value is not, {Describe(subject.Type)}");
        }

        var varies = frame.Varying || TypeParameterOccurrences.In(typed.NarrowedType).Count > 0;
        var known = ConversionFacts.KnownTest(subject.Type, target, varies);
        if(known == true && ConversionFacts.RequiredLength(target) is { } length)
        {
            var exact = LengthIs(typed, subject, length);
            if(match.Local is { IsDiscard: false } sized)
            {
                Emit(new Branch(typed, exact, Scope(typed, () => Bind(frame, sized, subject, typed)), null));
            }

            return (exact, null);
        }

        if(known is { } answer)
        {
            if(answer && match.Local is { } same)
            {
                Bind(frame, same, subject, typed);
            }

            if(!answer || varies)
            {
                frame.OnClosedTest?.Invoke();
            }

            return (Answer(typed, answer), null);
        }

        if(TypeClasses.Unaliased(subject.Type) is UnknownType || EnumFacts.TestsBox(subject.Type, target))
        {
            var holds = RuntimeTest(frame, typed, subject, target);
            if(match.Local is { IsDiscard: false } found)
            {
                Emit(new Branch(typed, holds, Scope(typed, () => Bind(frame, found, Hold(new Convert(typed, ConvertKind.Take, subject, target)), typed)), null));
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
            Emit(new Branch(typed, test, Scope(typed, () => Bind(frame, binding, Hold(new Convert(typed, ConvertKind.Narrow, subject, target)), typed)), null));
        }

        return (test, [(ConvertKind.Narrow, target)]);
    }

    private Operand Conjoined(StepScope frame, ConjunctionPattern conjunction, Operand subject, Observations? reads)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<StepScope, Operand>>();
        foreach(var operand in facts.Content.Of(conjunction).Pattern!.Parts)
        {
            steps.Add(nested =>
            {
                held = Narrowed(held, ref proved, operand);
                if(operand is TypeTestPattern typed && Plain(typed))
                {
                    (var test, proved) = Tested(nested, typed, held);
                    return test;
                }

                return Matches(nested, operand, held, reads);
            });
        }

        return All(frame, conjunction, steps, null);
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

    private Operand Membered(StepScope frame, PropertyPattern property, Operand subject, Observations? reads)
    {
        var held = subject;
        List<(ConvertKind Kind, IMistType To)>? proved = null;
        var steps = new List<Func<StepScope, Operand>>();
        var match = facts.Content.Match(property, subject.Type);
        foreach(var action in facts.Content.Of(property).Pattern!.Tests)
        {
            switch(action)
            {
                case TypeTestPattern typed:
                    steps.Add(nested =>
                    {
                        (var test, proved) = Tested(nested, typed, held);
                        return test;
                    });
                    break;
                case PropertyPattern when ClassOf(subject.Type) == TypeClass.Optional && match.Opens is { } payload:
                    steps.Add(nested =>
                    {
                        proved = [(ConvertKind.Unwrap, payload)];
                        return Hold(new Test(property, TestKind.IsPresent, held, null, Truth));
                    });
                    break;
                case PropertySubpattern sub:
                    steps.Add(nested =>
                    {
                        held = Narrowed(held, ref proved, sub);
                        var path = reads?.Member(sub);
                        var member = Observed(sub, held, path);
                        return Matches(nested, sub.Pattern, member, path?.Children);
                    });
                    break;
            }
        }

        return All(frame, property, steps, match.Local is { } binding
            ? () => Bind(frame, binding, Narrowed(held, ref proved, property), property)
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

    private Operand All(StepScope frame, object origin, List<Func<StepScope, Operand>> steps, Action? matched)
    {
        var index = 0;
        Operand? test = null;
        while(index < steps.Count && test is null)
        {
            var (next, closed) = frame.Evaluate(steps[index++]);
            test = Holds(next) ? null : next;
            if(Fails(next) && closed)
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
        var held = Scope(origin, () => Emit(new Store(origin, place, All(frame, origin, steps[index..], matched))));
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