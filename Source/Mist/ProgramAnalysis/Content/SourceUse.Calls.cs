using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct PossibleCall(SyntaxNode At, Expression? About, object Callee, IReadOnlyList<IMistType> Keys);

internal readonly partial record struct SourceUse
{
    // A named edge may exist even when lowering skips a count or a branch. Taking a method value is separate.
    public IEnumerable<PossibleCall> PotentialCalls(FlowGraphs graphs)
    {
        if(Call is { Selected: { } selected, Site: var call })
        {
            yield return new(call.Node, call, selected, call.ContextTypes);
            foreach(var (_, drop) in ReleaseCalls.InheritedDropReleases(graphs, call))
            {
                yield return new(call.Node, call, drop, ContextBinding.TypesOf(drop));
            }
        }

        if(Allocation is { Constructor: { } constructor } allocation)
        {
            yield return new(allocation.Node, allocation, constructor, allocation.ContextTypes);
        }

        if(Iteration is { } iteration)
        {
            var collection = iteration.Loop.Collection;
            foreach(var (called, _) in iteration.Calls())
            {
                yield return new(collection.Node, collection, called, ContextBinding.TypesOf(called as Method));
            }
        }

        if(Site is ObjectInitializerAssignment entry)
        {
            if(Add is { } add)
            {
                yield return new(entry.Node, entry.Value, add, ContextBinding.TypesOf(add));
            }
            else if(Initialized?.Setter is { } setter)
            {
                yield return new(entry.Node, entry.Value, setter, []);
            }
        }

        if(Access.Place.Site is { } site && Access.Slot.Owner is not null)
        {
            foreach(var accessor in Access.Accessors)
            {
                yield return new(site.Node, site, accessor, []);
            }
        }

        if(Access.Index is { } index)
        {
            foreach(var read in Reads(index.Site.Node, index.Site, index.Potential(), index.Site.Slice?.ContextTypes ?? []))
            {
                yield return read;
            }
        }

        if(Tested?.Getter is { } getter)
        {
            yield return new(((PropertySubpattern)Site).Node, null, getter, []);
        }

        if(List is { } list)
        {
            foreach(var read in Reads(list.Node, null, PatternCalls.Counted(list), list.Slice?.ContextTypes ?? []))
            {
                yield return read;
            }
        }

        if(Operation is { } applied)
        {
            var keys = applied.Method is CastOperator ? ContextBinding.TypesOf(applied.Method)
                : ContextBinding.TypesOf(applied.Method, type => applied.Closing.Apply(type, interner: null));
            yield return new(applied.Site.Node, applied.Site, applied.Method, keys);
        }
    }

    private static IEnumerable<PossibleCall> Reads(SyntaxNode node, Expression? about, IEnumerable<object> members, IReadOnlyList<IMistType> sliceContexts)
    {
        foreach(var member in members)
        {
            if(((object?)AccessorSlot.Read(member) ?? member as Method) is { } called)
            {
                yield return new(node, about, called, called is Method ? sliceContexts : []);
            }
        }
    }
}