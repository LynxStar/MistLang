using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

internal static class SequenceLengths
{
    public static SequenceOperation.Length? Of(InvocationExpression invocation)
    {
        return invocation.Sequence is SequenceOperation.Length length
            && Lengths.IsSized(length.Source.Type) && Lengths.IsSized(invocation.Type) ? length : null;
    }

    public static Expression? CopiedArray(NewExpression creation)
    {
        if(creation.Sequence is SequenceOperation.SpanConstruction(var source)
            && Requirement.Unrefined(source.Type) is ConstructedType { Definition: var definition, TypeArguments: [var sourceElement, _] }
            && definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            && Requirement.Unrefined(creation.Type) is ConstructedType { TypeArguments: [var resultElement, _] }
            && ReferenceEquals(sourceElement, resultElement))
        {
            return source;
        }

        return null;
    }
}