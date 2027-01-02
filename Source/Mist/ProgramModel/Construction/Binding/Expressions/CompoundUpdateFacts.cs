using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class CompoundUpdateFacts : ICompoundUpdateFacts
{
    public static readonly CompoundUpdateFacts Instance = new();

    public IMistType Underlying(IMistType type)
    {
        return OperatorAdmissibility.Underlying(type);
    }

    public bool IsError(IMistType type)
    {
        return AssignmentTargetFacts.Instance.IsError(type);
    }

    public bool IsNarrowedLocal(IFailureValue value)
    {
        return value is LocalReferenceExpression { IsNarrowed: true };
    }

    public IFailureValue DeclaredLocal(IFailureValue value)
    {
        var local = (LocalReferenceExpression)value;
        return new LocalReferenceExpression(local.Node, local.Local);
    }

    public bool IsBinary(IFailureValue value)
    {
        return value is BinaryExpression;
    }

    public IFailureValue BinaryRight(IFailureValue value)
    {
        return ((BinaryExpression)value).Right;
    }

    public int ArgumentCount(IFailureValue value)
    {
        return value is InvocationExpression call ? call.Arguments.Count : -1;
    }

    public IFailureValue Argument(IFailureValue value, int index)
    {
        return ((InvocationExpression)value).Arguments[index];
    }
}