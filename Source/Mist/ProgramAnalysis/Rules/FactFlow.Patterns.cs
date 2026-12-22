using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    // An arm is tested against the value the switch read at its head, and an earlier arm's guard may have
    // written the scrutinee since, so the arm learns only while the scrutinee still reads as that value.
    private FactState Tested(FactState state, SwitchExpression choice, SwitchArm arm, bool holds)
    {
        var scrutinee = choice.Scrutinee;
        var current = state;
        if(!state.Results.TryGetValue(scrutinee, out var evaluated) || !evaluated.Equals(reading.Read(ref current, scrutinee)))
        {
            return state;
        }

        var settled = !choice.Arms.TakeWhile(earlier => !ReferenceEquals(earlier, arm)).Any(earlier => earlier.Guard is not null);
        current = LearnSidePattern(LearnPattern(current, new Subject(scrutinee, evaluated, settled), arm.Pattern, arm.Node, holds), scrutinee, arm.Pattern, holds);
        foreach(var binding in holds ? Whole(arm.Pattern) : [])
        {
            if(current.Bindings.Get(binding) is { } bound)
            {
                current = current with { Bag = current.Bag.Add(new Fact(new Term(bound).Subtract(evaluated), Relation.Equal)) };
            }
        }

        return current;
    }

    private static IEnumerable<LocalVariable> Whole(Pattern pattern)
    {
        if(pattern.Binding is { } binding)
        {
            yield return binding;
        }

        var same = pattern is TypeTestPattern { Refinement: { } refinement } ? [refinement] : (pattern as ConjunctionPattern)?.Operands ?? [];
        foreach(var bound in same.SelectMany(Whole))
        {
            yield return bound;
        }
    }

    private FactState LearnPattern(FactState state, Subject subject, Pattern pattern, SyntaxNode node, bool holds)
    {
        var scrutinee = subject.Read;
        if((IntegralTypes.Range(scrutinee.Type) ?? (holds ? IntegralTypes.Range(pattern.NarrowedType) : null)) is { } range && Requirement.Of(pattern) is { } required)
        {
            if(range.High > long.MaxValue && Requirement.ComparesWith(pattern, long.MaxValue))
            {
                return state;
            }

            var term = Term(ref state, subject);
            var current = state;
            var denial = ContractReader.Denial(required, term, bound => reading.Symbol(ref current, bound));
            state = current;
            if(denial is not null)
            {
                if(!holds)
                {
                    state = state with { Bag = required.Bounds.IsEmpty ? Within(state.Bag, term, required.Values.Not()) : state.Bag.AddAlternatives(denial) };
                }
                else
                {
                    state = state with { Bag = Within(state.Bag, term, required.Values) };
                    foreach(var bound in required.Bounds)
                    {
                        if(reading.Symbol(ref state, bound) is { } symbol)
                        {
                            state = state with { Bag = state.Bag.Add(ContractReader.Compare(term, bound.Kind, symbol)) };
                        }
                    }
                }
            }
        }
        else if(RealRequirement.KindOf(scrutinee.Type) is { } realKind && RealRequirement.Of(pattern, realKind) is { } matched)
        {
            if(RealFacts.Within(holds ? matched : matched.Not(), Term(ref state, subject)) is { } within)
            {
                state = state with { Bag = within is [var only] ? only.Facts.Aggregate(state.Bag, (bag, fact) => bag.Add(fact)) : state.Bag.AddAlternatives(within) };
            }
        }
        else if(holds && IsString(scrutinee.Type) && Matching.Stated(pattern) is { Length: > 0 } patterns
            && Term(ref state, subject) is { Constant.IsZero: true, Variables: [var text] } read && read.Multipliers[0].IsOne)
        {
            var witness = FactReading.Fresh(ref state, scrutinee.Type, RefinementFindings.Display(scrutinee), node);
            state = state with
            {
                Bag = state.Bag.Add(new Fact(new Term(witness).Subtract(new Term(text)), Relation.Equal)),
                Details = state.Details.SetItem(witness, Knowledge.Unknown with { Matches = [.. patterns] }),
            };
        }
        else
        {
            state = SlotReads.LearnPattern(state, reading, scrutinee, pattern, holds);
            state = LearnParts(state, subject, pattern, node, holds);
        }

        return state;
    }

    // One fact about a value read alone, however many intervals the pattern leaves: alternatives multiply with every
    // disjunction the path already holds, and past the cap the bag keeps no relation between two values.
    private static Bag Within(Bag bag, Term term, Admitted values)
    {
        if(term is not { Constant.IsZero: true, Variables: [var value] } || !term.Multipliers[0].IsOne)
        {
            return bag.AddAlternatives(ContractReader.Intervals(values, term));
        }

        return values.IsEverything ? bag : bag.Add(Fact.In(value, new IntegralSet(values.Intervals.Select(interval =>
            new IntegralInterval(interval.Low == long.MinValue ? null : interval.Low, interval.High == long.MaxValue ? null : interval.High)))));
    }

    private static FactState LearnSidePattern(FactState state, Expression scrutinee, Pattern pattern, bool holds)
    {
        if(scrutinee is not LocalReferenceExpression subject)
        {
            return state;
        }

        if(RealRequirement.KindOf(subject.Type) is { } kind && RealRequirement.Of(pattern, kind) is { } matched)
        {
            return RealKnowledge.Narrow(state, subject.Local, holds ? matched : matched.Not());
        }

        return holds && pattern is ListPattern list ? Sliced(state, subject, list) : state;
    }
}