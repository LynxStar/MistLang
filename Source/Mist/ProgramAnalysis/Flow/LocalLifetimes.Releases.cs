using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Flow;

internal readonly record struct ExitDrop(object Holder, string Name, Method Drop, SyntaxNode At, bool IsAwait,
    LocalDeclarationStatement? Declaration = null, bool IsReached = true);

internal sealed partial class LocalLifetimes
{
    public static IEnumerable<ExitDrop> ReleaseEffects(FlowGraphs graphs, object root, object? member, IReadOnlyList<object>? nodes = null)
    {
        return Releases(graphs, root, member, nodes).Where(exit => exit is { IsAwait: false, IsReached: true });
    }

    public static IEnumerable<ExitDrop> Releases(FlowGraphs graphs, object root, object? member, IReadOnlyList<object>? nodes = null, LocalTiers? tiers = null)
    {
        if(BodyWalker.ScopeBody(root) is not { } start)
        {
            return [];
        }

        return tiers is null ? graphs.ExitsOf(root, member, calls) : calls(tiers);

        IEnumerable<ExitDrop> calls(LocalTiers held)
        {
            var scope = new ScopeReleases(graphs, root, start, member, nodes ?? [.. BodyWalker.ScopeNodes(start)], held);
            foreach(var value in scope.Values())
            {
                foreach(var (drop, wait) in value.Targets(graphs))
                {
                    yield return new(value.Holder, value.Name, drop, value.At, wait, value.Declaration, value.IsReached);
                }
            }
        }
    }
}

internal readonly record struct ExitValue(object Holder, string Name, IMistType Type, SyntaxNode At,
    LocalDeclarationStatement? Declaration = null, bool IsReached = true, bool Awaitable = false, bool Results = false,
    ConcreteType? Storage = null, bool Open = false)
{
    public static ExitValue Temporary(string name, Expression value, bool awaitable = false, bool results = false)
    {
        return new(value, name, value.Type, value.Node, Awaitable: awaitable, Results: results);
    }

    public IEnumerable<(Method Drop, bool IsAwait)> Targets(FlowGraphs graphs)
    {
        if(Storage is { } owner)
        {
            return ReleaseCalls.FieldDrops(graphs.Clones, Type, owner, closing: null, [], opensUnions: true, graphs.UnknownDrop)
                .Select(call => (call.Drop, false));
        }

        return Open ? [(graphs.UnknownDrop, false)] : ReleaseCalls.Ending(graphs, Type, Awaitable, Results);
    }
}