using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

        var use = SourceUse.Of(node);
        if(use.Deferred is not null || node is InterpolatedStringHole)
        {
            yield break;
        }

        foreach(var run in LocalRuns(use))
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

    public IEnumerable<MemberRun> RunsAt(SourceUse use)
    {
        if(use.Writer is { } writer && use.Access.Place.Site is { } target)
        {
            return RunsAt(SourceUse.Of(writer)).Where(run => ReferenceEquals(run.Site, target));
        }

        if(use.Update is not { } update)
        {
            return LocalRuns(use).Select(Prepare);
        }

        var storage = update.Storage;
        var access = update.Destination;
        var reads = access.Place.ReturnsRef ? Evaluate(SourceUse.Of(storage))
            : access.Reads ? Access(storage) : [];
        var stores = storage == update.Target ? Evaluate(use) : Access(storage, update.Value, access.Reads);
        return reads.Concat(stores).Select(Prepare);
    }

    private IEnumerable<MemberRun> LocalRuns(SourceUse use)
    {
        return use switch
        {
            { List: { } list } => Run(list).Concat(list.Elements.SelectMany(element => Element(list, element))),
            { Tested: not null } or { Allocation: not null } => Run(use.Site),
            { Iteration: { } calls } => calls.Start().Concat(Current(calls.Loop)).Concat(Disposal(calls.Loop)),
            { Update: { Kind: not WriteKind.Compound, Target: var target } } when StorageLocations.ReturnedReference(target) is not null => Access(target),
            _ => Evaluate(use),
        };
    }
}