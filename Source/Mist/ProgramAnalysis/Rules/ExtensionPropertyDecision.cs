using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Rules;

internal static class ExtensionPropertyDecision
{
    public static MistDiagnostic? Declaration(Property property)
    {
        // The declaration retains every accessor, including those superseded in the model's setter slot.
        return property is { DeclaringBlock: not null, DeclarationNode: BlockPropertyPropertyDeclarationNode declaration }
            && declaration.Accessors.Any(accessor => accessor is BlockSetAccessorAccessorDeclarationNode
                or ExpressionSetAccessorAccessorDeclarationNode
                or BlockInitAccessorAccessorDeclarationNode
                or ExpressionInitAccessorAccessorDeclarationNode)
            ? ProgramAnalysisDiagnostics.ReadonlyExtensionProperty
            : null;
    }
}