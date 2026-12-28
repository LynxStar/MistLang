using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class ClrDeclarationAnalyzer : IProgramAnalyzer
{
    public string Id => "clr-declaration";

    public void Analyze(AnalysisContext context)
    {
        foreach(var (attribute, onEnum) in SourceAttributes.WithTargets(context.Types, context.Extensions))
        {
            if(FlagsTarget(attribute, onEnum) is { } target && !context.HasReported(attribute.Node))
            {
                context.Report(BackendDiagnostics.FlagsOnMistDeclaration, attribute.Node, [], new EnumValue(target));
            }
        }

        foreach(var conformance in context.Conformances)
        {
            if(ForeignTarget(conformance))
            {
                context.Report(BackendDiagnostics.ForeignConformance, conformance.DeclarationNode, [],
                    DiagnosticSnapshot.Type(conformance.ConformingType), DiagnosticSnapshot.Type(conformance.AbstractType));
            }
        }
    }

    internal static string? FlagsTarget(DeclaredAttribute attribute, bool onEnum)
    {
        if(attribute.AttributeType is ClassType { Assembly.Kind: MistAssemblyKind.Ambient, FullyQualifiedName: "System.FlagsAttribute" })
        {
            return onEnum ? "A Mist enum" : "This declaration";
        }

        return null;
    }

    internal static bool ForeignTarget(ConformanceDeclaration conformance)
    {
        return conformance.ConformingType.Assembly.Kind == MistAssemblyKind.Ambient;
    }
}
