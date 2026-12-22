using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    /// <summary>
    /// What a pattern is tested on. <see cref="Evaluated"/> is the value the test saw; a subject with none is read now.
    /// A part of it is read through <see cref="Read"/>, which is the part the test saw only while the flow still holds
    /// the evaluated value under <see cref="FactState.Results"/>: <see cref="PartWritten"/> forgets it at a write to any
    /// part, because such a write leaves the whole the same value. <see cref="As"/> is the type an earlier test of the
    /// same value settled.
    /// </summary>
    private readonly record struct Subject(Expression Read, Term? Evaluated = null, IMistType? As = null)
    {
        public IMistType Type => As ?? Read.Type;
    }

    private Term Term(ref FactState state, Subject subject)
    {
        return subject.Evaluated ?? reading.Read(ref state, subject.Read);
    }

    private bool Unchanged(ref FactState state, Subject subject)
    {
        return subject.Evaluated is not { } evaluated || evaluated.Equals(reading.Read(ref state, subject.Read));
    }

    private static FactState PartWritten(FactState state, object holder)
    {
        if(holder is not MemberHolder part || !IsTupleField(part))
        {
            return state;
        }

        var wholes = new HashSet<Value> { part.Receiver };
        var members = state.Bindings.Order.OfType<MemberHolder>().Where(IsTupleField).ToList();
        while(members.Any(member => wholes.Contains(state.Bindings.Values[member]) && wholes.Add(member.Receiver)))
        {
            continue;
        }

        var stale = state.Results.Where(result => result.Value.Variables.Any(wholes.Contains)).Select(result => result.Key).ToList();
        return stale.Count == 0 ? state : state with { Results = state.Results.RemoveRange(stale) };
    }

    private static FactState Never(FactState state)
    {
        return state with { Bag = state.Bag.Add(new Fact(new Term(1))) };
    }
}