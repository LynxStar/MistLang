using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    public static FlowContent Open()
    {
        return new FlowContent(CloneDerivation.Empty, TypeSubstitution.Empty);
    }

    public IEnumerable<object> WaitEdges(object node, bool conservative)
    {
        if(conservative && node is PropertyReferenceExpression or MemberAccessExpression or IndexExpression)
        {
            foreach(var accessor in AccessorSlot.Of(node).Accessors(AccessDirection.ReadWrite))
            {
                yield return accessor;
            }
        }

        foreach(var run in LocalRuns(node))
        {
            if(run.Kind == RunKind.Wait)
            {
                yield return RunKind.Wait;
            }
            else if(run.Kind != RunKind.Deferred && (conservative || run.Member is not (Property { DeclaringType: AbstractType } or Indexer { DeclaringType: AbstractType }))
                && run.EntryPoint(run.Implementation ?? run.Member) is { } entry)
            {
                yield return entry;
            }
        }
    }

    private IEnumerable<MemberRun> LocalRuns(object node)
    {
        return node switch
        {
            ListPattern list => Run(list).Concat(list.Elements.SelectMany(element => Element(list, element))),
            PropertySubpattern or NewExpression => Run(node),
            ForEachStatement loop => Enumeration(loop).Concat(Current(loop)).Concat(Disposal(loop)),
            _ when SourceWrite.Assignment(node) is { Target: var target } && StorageLocations.ReturnedReference(target) is not null => Access(target),
            FunctionReferenceExpression or InterpolatedStringHole => [],
            _ => Evaluate(node),
        };
    }
}