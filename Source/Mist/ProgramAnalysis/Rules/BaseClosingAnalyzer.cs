using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class BaseClosingAnalyzer : IProgramAnalyzer
{
    public string Id => "base-closing-values";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<ConcreteType>())
        {
            if(type.CloneSource is { } source && Bases(source).Any(written => BaseClosings.WithoutValue(written) is not null))
            {
                continue;
            }

            var bases = Bases(type).ToList();
            for(var i = 0; i < bases.Count; i++)
            {
                Judge(context, bases[i], Site(type, i, bases.Count));
            }

            foreach(var conformance in type.ConformancesList)
            {
                Judge(context, conformance.AbstractType, conformance.DeclarationNode);
            }
        }
    }

    private static void Judge(AnalysisContext context, IMistType written, SyntaxNode? node)
    {
        if(node is not null && BaseClosings.WithoutValue(written) is var (closing, slot))
        {
            context.Report(ProgramModelDiagnostics.ClosingHasNoValue, node, [],
                DiagnosticSnapshot.Type(closing), new NameValue(slot.Name), new OptionalValue(SlotKind.Name, null));
        }
    }

    private static IEnumerable<MistType> Bases(ConcreteType type)
    {
        return type.BaseType is { } parent ? type.BaseAbstractTypes.Prepend(parent) : type.BaseAbstractTypes;
    }

    private static SyntaxNode? Site(ConcreteType type, int position, int count)
    {
        if(type.NewtypeDeclaration is { } newtype)
        {
            return newtype;
        }

        if(type.DeclarationNode is not BodyTypeTypeDeclarationNode { TypeBody.BaseList: { } list })
        {
            return type.DeclarationNode;
        }

        // A refused entry leaves no base behind, and a synthesized conformance follows the written ones.
        SyntaxNode[] entries = [list.First, .. list.BaseTypeRefs];
        return entries.Length <= count && position < entries.Length ? entries[position] : list;
    }
}