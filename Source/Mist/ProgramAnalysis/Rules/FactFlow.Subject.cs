using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    /// <summary>
    /// What a pattern is tested on. <see cref="Evaluated"/> is the value the test saw where the flow holds it; a part
    /// with none is read now, which is that value only while nothing has run since the test: <see cref="Settled"/> is
    /// false once an earlier arm's guard may have written a place the pattern reads through.
    /// </summary>
    private readonly record struct Subject(Expression Read, Term? Evaluated = null, bool Settled = true);

    private Term Term(ref FactState state, Subject subject)
    {
        return subject.Evaluated ?? reading.Read(ref state, subject.Read);
    }

    private bool Unchanged(ref FactState state, Subject subject)
    {
        return subject.Evaluated is not { } evaluated || evaluated.Equals(reading.Read(ref state, subject.Read));
    }
}