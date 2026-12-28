using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Read assignment direction before visiting its children to record the correct accessors.
/// Scope cleanup follows <see cref="LocalLifetimes.Releases"/>.
/// </summary>
internal sealed partial class ContextCalls
{
    private void Walk(SourceRoot root, Frame entered)
    {
        var pending = new Stack<(object Node, Frame Frame)>();
        var scopes = new List<(object Scope, Frame Frame)> { (root.Root, entered) };
        var declared = new Dictionary<LocalDeclarationStatement, Frame>(ReferenceEqualityComparer.Instance);
        var accesses = new SourceAccesses();
        pending.Push((root.Root, entered));

        while(pending.TryPop(out var visit))
        {
            var (node, frame) = visit;

            switch(node)
            {
                case WithBlockStatement scope:
                    if(!tiers.IsView(flowGraphs, scope))
                    {
                        Drop(scope.Value, frame);
                    }

                    pending.Push((scope.Body, frame with { Held = new ContextHeld(scope.KeyType, frame.Held) }));
                    pending.Push((scope.Value, frame));
                    continue;

                case LocalFunctionStatement function:
                    _ = local.Add(function.Function);
                    var inner = frame with { Within = function.Function };
                    scopes.Add((function, inner));
                    pending.Push((function.Body, inner));
                    continue;

                case LambdaExpression lambda:
                    scopes.Add((lambda, frame));
                    break;

                case AsyncBlockExpression block:
                    scopes.Add((block.Body, frame));
                    break;

                case LocalDeclarationStatement declaration:
                    declared[declaration] = frame;
                    break;
            }

            var use = accesses.Named(node);
            accesses.Include(use);
            foreach(var call in use.PotentialCalls(flowGraphs))
            {
                Record(call.At, call.About, call.Callee, call.Keys, frame);
            }

            if(use.Deferred is { } reference)
            {
                Record(reference.Node, reference, reference.Method, reference.ContextTypes, frame);
            }

            foreach(var child in BodyWalker.ChildrenOf(node).Reverse())
            {
                pending.Push((child, frame));
            }
        }

        foreach(var (scope, frame) in scopes)
        {
            foreach(var exit in LocalLifetimes.Releases(flowGraphs, scope, root.Member))
            {
                Record(exit.At, about: null, exit.Drop, ContextBinding.TypesOf(exit.Drop), exit.Declaration is { } declaration ? declared.GetValueOrDefault(declaration, frame) : frame);
            }
        }
    }

    private void Drop(Expression value, Frame frame)
    {
        foreach(var (drop, _) in ReleaseCalls.Drops(flowGraphs.Clones, value.Type, awaitable: false))
        {
            Record(value.Node, value, drop, ContextBinding.TypesOf(drop), frame);
        }
    }

    private static IEnumerable<(Constructor From, Constructor Chained, IReadOnlyList<IMistType> Keys)> Chains(ConcreteType type)
    {
        foreach(var constructor in type.ConstructorsList)
        {
            if(!constructor.Modifiers.IsStatic && ConstructionCalls.ChainedOf(constructor) is Constructor chained)
            {
                yield return (constructor, chained, ConstructionCalls.ChainContextTypes(constructor, chained));
            }
        }
    }
}