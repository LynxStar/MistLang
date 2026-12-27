using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal sealed record ValueProbe(IMistType Type, bool Absent, bool Entry, int? Length);

internal abstract record ValueAction
{
    public sealed record Wrap(Expression Source, IMistType Payload, bool Success, bool Absent) : ValueAction;

    public sealed record Identity(Expression Source) : ValueAction;

    public sealed record Propagate(Expression Source, ElementReadExpression Error, ReturnStatement Failure) : ValueAction;

    public sealed record View(Expression Source, IMistType Target, bool Checked, Pattern? Refinement) : ValueAction;

    public sealed record TypeObject(IMistType Referent) : ValueAction;
}