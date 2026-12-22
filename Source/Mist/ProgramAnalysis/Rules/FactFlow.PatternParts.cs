using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    // Whether a value is of a type never changes, so each test of one value has one answer on every path; holding it
    // outside the state keeps two paths' answers the same value, which a join would otherwise tell apart.
    private readonly Dictionary<(Value Tested, IMistType Type), Value> typeTests = [];

    private delegate FactState Test(FactState state, bool holds);

    private FactState LearnParts(FactState state, Subject subject, Pattern pattern, SyntaxNode node, bool holds)
    {
        if(Truth(pattern, holds) is { } truth)
        {
            if(subject.Read is BinaryExpression { Left: var left, Right: var right } && state.Results.ContainsKey(left) && state.Results.ContainsKey(right))
            {
                state = Learn(state, subject.Read, truth);
            }

            return state with { Bag = state.Bag.Add(new Fact(Term(ref state, subject).Subtract(new Term(truth ? 1 : 0)), Relation.Equal)) };
        }

        switch(pattern)
        {
            case CatchAllPattern:
                return holds ? state : Never(state);

            case NegatedPattern negated:
                return LearnPattern(state, subject, negated.Operand, node, !holds);

            case TypeTestPattern { Refinement: null } test:
                return Typed(state, subject, test.NarrowedType, test, holds);

            case TypeTestPattern { Refinement: { } refinement } test:
                return Every(state, [(tested, held) => Typed(tested, subject, test.NarrowedType, test, held), Asks(subject with { As = test.NarrowedType }, refinement, node)], holds);

            case ConjunctionPattern conjunction:
                return Every(state, Operands(subject, conjunction.Operands, node), holds);

            case DisjunctionPattern disjunction:
                return Every(state, [.. Operands(subject, disjunction.Operands, node).Select<Test, Test>(operand => (tested, held) => operand(tested, !held))], !holds);

            case TuplePattern or PropertyPattern:
                var parts = Parts(ref state, subject, pattern);
                var asked = (pattern as PropertyPattern)?.TypeTest?.NarrowedType ?? (pattern as TuplePattern)?.TestedType
                    ?? (OptionalUnion.IsOptional(SlotReads.Plain(subject.Read.Type)) ? pattern.NarrowedType : null);
                if(holds)
                {
                    state = asked is null ? state : Typed(state, subject, asked, pattern, holds);
                    return parts.Aggregate(state, (learned, part) => Matched(learned, part.Read, part.Pattern, node));
                }

                List<Test> tests = asked is null ? [] : [(tested, held) => Typed(tested, subject, asked, pattern, held)];
                tests.AddRange(parts.Where(part => !AlwaysMatches(part.Pattern)).Select(part => part.Read is { } read ? Asks(read, part.Pattern, node) : (tested, _) => tested));
                return pattern is TuplePattern { OpenPack: not null } ? state : Every(state, tests, holds);

            case ListPattern list when holds:
                return list.Elements.Where(element => element.Subpattern is not null).Aggregate(state, (learned, element) => Matched(learned, null, element.Subpattern!, node));

            default:
                return state;
        }
    }

    private Test Asks(Subject subject, Pattern pattern, SyntaxNode node)
    {
        return (state, holds) => LearnPattern(state, subject, pattern, node, holds);
    }

    private List<Test> Operands(Subject subject, IReadOnlyList<Pattern> operands, SyntaxNode node)
    {
        var tests = new List<Test>();
        foreach(var operand in operands)
        {
            tests.Add(Asks(subject, operand, node));
            subject = operand is TypeTestPattern test ? subject with { As = test.NarrowedType } : subject;
        }

        return tests;
    }

    private FactState Every(FactState state, IReadOnlyList<Test> tests, bool holds)
    {
        if(holds)
        {
            return tests.Aggregate(state, (learned, test) => test(learned, true));
        }

        FactState? failed = null;
        var passed = state;
        foreach(var test in tests)
        {
            var rejected = test(passed, false);
            if(!rejected.Bag.Unreachable)
            {
                if(ReferenceEquals(rejected.Bag, passed.Bag))
                {
                    return state;
                }

                failed = failed is null ? rejected : Either(state, failed, rejected);
            }

            passed = test(passed, true);
            if(passed.Bag.Unreachable)
            {
                break;
            }
        }

        return failed ?? Never(state);
    }

    private FactState Either(FactState before, FactState first, FactState second)
    {
        var joined = Join(first, second);
        return joined with { Details = before.Details.SetItems(joined.Details), Ranges = before.Ranges.SetItems(joined.Ranges) };
    }

    private FactState Matched(FactState state, Subject? read, Pattern part, SyntaxNode node)
    {
        var bound = Whole(part).Where(binding => state.Bindings.Get(binding) is not null).ToList();
        if(read is not { } known)
        {
            return bound is [var first, ..] ? LearnPattern(state, new Subject(new LocalReferenceExpression(part.Node, first)), part, node, holds: true) : state;
        }

        state = LearnPattern(state, known, part, node, holds: true);
        var term = Term(ref state, known);
        foreach(var binding in bound.Where(binding => RealRequirement.KindOf(binding.Type) is null && RealRequirement.KindOf(known.Read.Type) is null))
        {
            state = state with { Bag = state.Bag.Add(new Fact(new Term(state.Bindings.Values[binding]).Subtract(term), Relation.Equal)) };
        }

        return state;
    }

    private List<(Subject? Read, Pattern Pattern)> Parts(ref FactState state, Subject subject, Pattern pattern)
    {
        var parts = new List<(Subject? Read, Pattern Pattern)>();
        var unchanged = Unchanged(ref state, subject);
        if(pattern is TuplePattern tuple)
        {
            var literal = subject.Read as TupleLiteralExpression;
            var fields = TupleStorage.PositionalFields(subject.Read.Type);
            for(var i = 0; i < tuple.Elements.Count; i++)
            {
                Subject? element = null;
                if(literal is not null)
                {
                    element = i < literal.Elements.Count && state.Results.TryGetValue(literal.Elements[i], out var evaluated) ? new Subject(literal.Elements[i], evaluated) : null;
                }
                else if(unchanged && i < fields.Count && tuple.Elements[i] is not CatchAllPattern { Binding: null })
                {
                    element = Now(ref state, FactReading.Through(subject.Read, fields[i]));
                }

                parts.Add((element, tuple.Elements[i]));
            }
        }

        foreach(var member in (pattern as PropertyPattern)?.Subpatterns ?? [])
        {
            var stable = unchanged && member is { IsMemberFailed: false, Member: FieldResult or PropertyResult } && StableMembers.IsStable(member.Member);
            parts.Add((stable ? Now(ref state, new MemberAccessExpression(member.Node, subject.Read, member.MemberName, member.MemberType, member: member.Member)) : null, member.Pattern));
        }

        return parts;
    }

    private Subject Now(ref FactState state, Expression part)
    {
        return new Subject(part, reading.Read(ref state, part));
    }

    private static bool AlwaysMatches(Pattern pattern)
    {
        return pattern switch
        {
            CatchAllPattern => true,
            TuplePattern { TestedType: null, OpenPack: null } tuple => tuple.Elements.All(AlwaysMatches),
            ConjunctionPattern conjunction => conjunction.Operands.All(AlwaysMatches),
            _ => false,
        };
    }

    private static bool? Truth(Pattern pattern, bool holds)
    {
        if(Requirement.Unrefined(pattern.NarrowedType).FullyQualifiedName != WellKnownTypes.Boolean.FullyQualifiedName || Requirement.Of(pattern) is not { Bounds.Length: 0 } stated)
        {
            return null;
        }

        var values = holds ? stated.Values : stated.Values.Not();
        return values.Contains(1) == values.Contains(0) ? null : values.Contains(1);
    }

    private FactState Typed(FactState state, Subject subject, IMistType asked, Pattern test, bool holds)
    {
        if(test is not TypeTestPattern { TestsAbsence: true } && Requirement.Unrefined(subject.Type).FullyQualifiedName == Requirement.Unrefined(asked).FullyQualifiedName
            && (Countable(subject.Type) || RealRequirement.KindOf(subject.Type) is not null))
        {
            return holds ? state : Never(state);
        }

        if(IntegralTypes.Range(subject.Read.Type) is not null || RealRequirement.KindOf(subject.Read.Type) is not null
            || Term(ref state, subject) is not { Constant.IsZero: true, Variables: [var owner] } term || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        if(!typeTests.TryGetValue((owner, asked), out var answer))
        {
            answer = new Value(subject.Read.Type, $"{RefinementFindings.Display(subject.Read)} is {asked.Name}", test.Node);
            typeTests.Add((owner, asked), answer);
        }

        return state with { Bag = state.Bag.Add(new Fact(new Term(answer).Subtract(new Term(holds ? 1 : 0)), Relation.Equal)) };
    }
}