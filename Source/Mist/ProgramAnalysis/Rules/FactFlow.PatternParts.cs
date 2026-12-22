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

    private FactState LearnParts(FactState state, Subject subject, Pattern pattern, SyntaxNode node, bool holds)
    {
        switch(pattern)
        {
            case ComparisonPattern or CatchAllPattern when Truth(pattern, holds) is { } truth && subject is { Settled: true, Read: BinaryExpression or LocalReferenceExpression } && Unchanged(ref state, subject):
                return subject.Read is BinaryExpression { Left: var left, Right: var right } && !(state.Results.ContainsKey(left) && state.Results.ContainsKey(right))
                    ? state : Learn(state, subject.Read, truth);

            case NegatedPattern negated:
                return LearnPattern(state, subject, negated.Operand, node, !holds);

            case TypeTestPattern test:
                state = Typed(state, subject, test, holds);
                return holds && test.Refinement is { } refinement ? LearnPattern(state, subject, refinement, node, holds) : state;

            case ConjunctionPattern conjunction when holds:
                return conjunction.Operands.Aggregate(state, (learned, operand) => LearnPattern(learned, subject, operand, node, holds));

            case DisjunctionPattern disjunction when !holds:
                return disjunction.Operands.Aggregate(state, (learned, operand) => LearnPattern(learned, subject, operand, node, holds));

            case ConjunctionPattern conjunction:
                return conjunction.Operands.Where(operand => !AlwaysMatches(operand)).ToList() is [var only] ? LearnPattern(state, subject, only, node, holds) : state;

            case TuplePattern or PropertyPattern or ListPattern:
                var (parts, total) = Parts(ref state, subject, pattern);
                if(!holds)
                {
                    return total && parts.Where(part => !AlwaysMatches(part.Pattern)).ToList() is [({ } read, var failed)]
                        ? LearnPattern(state, read, failed, node, holds) : state;
                }

                if(pattern is PropertyPattern { TypeTest: { } typed })
                {
                    state = Typed(state, subject, typed, holds);
                }

                foreach(var (read, part) in parts)
                {
                    state = Matched(state, read, part, node);
                }

                return state;

            default:
                return state;
        }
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

    private (List<(Subject? Read, Pattern Pattern)> Parts, bool Total) Parts(ref FactState state, Subject subject, Pattern pattern)
    {
        var parts = new List<(Subject? Read, Pattern Pattern)>();
        var unchanged = Unchanged(ref state, subject);
        switch(pattern)
        {
            case TuplePattern tuple:
                var literal = subject.Read as TupleLiteralExpression;
                var fields = TupleStorage.PositionalFields(subject.Read.Type);
                for(var i = 0; i < tuple.Elements.Count; i++)
                {
                    Subject? element = null;
                    if(literal is not null)
                    {
                        element = i < literal.Elements.Count && state.Results.TryGetValue(literal.Elements[i], out var evaluated)
                            ? new Subject(literal.Elements[i], evaluated, subject.Settled) : null;
                    }
                    else if(unchanged && subject.Settled && i < fields.Count)
                    {
                        element = subject with { Read = FactReading.Through(subject.Read, fields[i]), Evaluated = null };
                    }

                    parts.Add((element, tuple.Elements[i]));
                }

                return (parts, tuple.TestedType is null && tuple.OpenPack is null);

            case PropertyPattern property:
                foreach(var member in property.Subpatterns)
                {
                    var stable = unchanged && member is { IsMemberFailed: false, Member: FieldResult or PropertyResult } && StableMembers.IsStable(member.Member);
                    parts.Add((stable ? subject with { Read = new MemberAccessExpression(member.Node, subject.Read, member.MemberName, member.MemberType, member: member.Member), Evaluated = null } : null,
                        member.Pattern));
                }

                return (parts, property.TypeTest is null && !OptionalUnion.IsOptional(SlotReads.Plain(subject.Read.Type)));

            default:
                parts.AddRange(((ListPattern)pattern).Elements.Where(element => element.Subpattern is not null).Select(element => ((Subject?)null, element.Subpattern!)));
                return (parts, false);
        }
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

    private FactState Typed(FactState state, Subject subject, TypeTestPattern test, bool holds)
    {
        if(IntegralTypes.Range(subject.Read.Type) is not null || RealRequirement.KindOf(subject.Read.Type) is not null
            || Term(ref state, subject) is not { Constant.IsZero: true, Variables: [var owner] } term || !term.Multipliers[0].IsOne)
        {
            return state;
        }

        if(!typeTests.TryGetValue((owner, test.NarrowedType), out var answer))
        {
            answer = new Value(subject.Read.Type, $"{RefinementFindings.Display(subject.Read)} is {test.NarrowedType.Name}", test.Node);
            typeTests.Add((owner, test.NarrowedType), answer);
        }

        return state with { Bag = state.Bag.Add(new Fact(new Term(answer).Subtract(new Term(holds ? 1 : 0)), Relation.Equal)) };
    }
}