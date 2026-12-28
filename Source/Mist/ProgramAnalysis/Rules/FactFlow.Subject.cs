using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    /// <summary>
    /// What a pattern is tested on. <see cref="Evaluated"/> is the value the test saw; a subject with none is read now.
    /// A write to one element of a tuple leaves the tuple the same value, so an element the test saw cannot be read
    /// back through <see cref="Read"/> later: <see cref="Kept"/> reads every element of a tested tuple where the tuple
    /// is evaluated and holds each under <see cref="FactState.Results"/>. <see cref="As"/> is the type an earlier test
    /// of the same value settled.
    /// </summary>
    private readonly record struct Subject(Expression Read, Term? Evaluated = null, IMistType? As = null)
    {
        public IMistType Type => As ?? Read.Type;
    }

    private readonly HashSet<Expression> subjects = new(Tested(graph), ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(Expression Whole, Field Element), MemberAccessExpression> elements = [];

    private static IEnumerable<Expression> Tested(FlowGraph? graph)
    {
        var tested = new Stack<Expression>((graph?.Blocks.SelectMany(block => block.Steps) ?? [])
            .Select(step => step.SelectionTarget?.Scrutinee ?? (step.Node as IsPatternExpression)?.Scrutinee).OfType<Expression>().Distinct());
        while(tested.TryPop(out var read))
        {
            yield return read;
            ((read as TupleLiteralExpression)?.Elements.ToList() ?? []).ForEach(tested.Push);
        }
    }

    private Term Term(ref FactState state, Subject subject)
    {
        return subject.Evaluated ?? reading.Read(ref state, subject.Read);
    }

    private bool Unchanged(ref FactState state, Subject subject)
    {
        return subject.Evaluated is not { } evaluated || evaluated.Equals(reading.Read(ref state, subject.Read));
    }

    private FactState Kept(FactState state, Expression whole)
    {
        return whole is TupleLiteralExpression || !subjects.Contains(whole) ? state : Elements(state, whole);
    }

    private FactState Elements(FactState state, Expression whole)
    {
        foreach(var field in TupleStorage.PositionalFields(whole.Type))
        {
            if(!elements.TryGetValue((whole, field), out var element))
            {
                element = FactReading.Through(whole, field);
                elements.Add((whole, field), element);
            }

            var seen = reading.Read(ref state, element);
            state = Elements(state with { Results = state.Results.SetItem(element, seen) }, element);
        }

        return state;
    }

    private Subject? Element(ref FactState state, Subject whole, Field field)
    {
        if(elements.TryGetValue((whole.Read, field), out var kept))
        {
            return state.Results.TryGetValue(kept, out var seen) ? new Subject(kept, seen) : null;
        }

        if(whole.Evaluated is not null)
        {
            return null;
        }

        var element = FactReading.Through(whole.Read, field);
        _ = reading.Read(ref state, element);
        return new Subject(element);
    }

    private static FactState Never(FactState state)
    {
        return state with { Bag = state.Bag.Add(new Fact(new Term(1))) };
    }
}