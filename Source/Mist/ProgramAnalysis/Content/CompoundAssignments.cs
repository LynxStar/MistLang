using System.Runtime.CompilerServices;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramAnalysis.Content;

/// <summary>
/// Cache one expansion per node so rules keyed by operation identity share it.
/// </summary>
internal sealed class CompoundAssignments
{
    private readonly ConditionalWeakTable<CompoundAssignmentExpression, AssignmentExpression> longForms = [];

    public AssignmentExpression LongForm(CompoundAssignmentExpression compound)
    {
        return longForms.GetValue(compound, Expand);
    }

    public static AssignmentExpression Expand(CompoundAssignmentExpression written)
    {
        var write = SourceWrite.Of(written);
        return new AssignmentExpression(
            written.Node,
            write.Target,
            new BinaryExpression(written.Node, write.Target, written.OperatorKind, write.Operand, written.ResultType)
            {
                Operator = written.Operator,
                OperatorClosing = written.OperatorClosing,
                ParameterTypes = written.ParameterTypes,
            },
            write.Target.Type);
    }
}