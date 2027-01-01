using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Content;

internal sealed record LengthTest(IReadOnlyList<int> Path, int Length);

internal sealed record ValueProbe(IMistType Type, bool Absent, bool Entry, IReadOnlyList<LengthTest> Lengths)
{
    public int? Length => Lengths is [{ Path.Count: 0 } test] ? test.Length : null;
}

internal abstract record ValueAction
{
    public sealed record CheckedClone(Method Helper, IMistType Success, IMistType Error) : ValueAction;

    public sealed record Wrap(Expression Source, IMistType Payload, bool Success, bool Absent) : ValueAction;

    public sealed record RegexConversion(Expression Source, bool Compile) : ValueAction;

    public sealed record Identity(Expression Source) : ValueAction;

    public sealed record Propagate(Expression Source, ElementReadExpression Error, ReturnStatement Failure) : ValueAction;

    public sealed record View(Expression Source, IMistType Target, bool Checked, Pattern? Refinement) : ValueAction;

    public sealed record TypeObject(IMistType Referent) : ValueAction;
}