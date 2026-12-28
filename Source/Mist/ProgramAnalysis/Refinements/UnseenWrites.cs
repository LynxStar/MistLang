using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// Captured writes, a ref-like value a call builds from what it is handed by reference, and refs to storage
/// <see cref="BodyHolders"/> cannot name can invalidate facts outside this body's flow. Proofs have no runtime
/// guard, so these holders and aliases retain only declared types, which still constrain every write.
/// </summary>
internal static class UnseenWrites
{
    public static readonly IReadOnlySet<object> None = ImmutableHashSet<object>.Empty;

    public static IReadOnlySet<object> Of(object root, CompoundAssignments compounds)
    {
        return Of(NestedBodies.Of(root, compounds));
    }

    public static IReadOnlySet<object> Of(NestedBodies nested, IReadOnlyDictionary<object, HashSet<Expression>>? writes = null)
    {
        var unseen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach(var capture in nested.Scopes)
        {
            unseen.UnionWith(writes is null ? capture.Writes : capture.Captured(capture.Inside.SelectMany(site => writes.GetValueOrDefault(site) ?? [])));
        }

        foreach(var node in nested.Nodes)
        {
            switch(node)
            {
                case Expression { Type: var type } built and (InvocationExpression or NewExpression) when RefStructs.Is(type):
                    unseen.UnionWith(WriteEffects.Referents(built).Select(Referenced).OfType<object>());
                    break;

                case InvocationExpression call:
                    AddByRef(unseen, call);
                    break;

                case NewExpression creation:
                    AddByRef(unseen, creation);
                    break;

                case RefRebindStatement when SourceBinding.Of(node) is { Local: var local } rebind:
                    _ = unseen.Add(local);
                    var locations = BodyHolders.ReturnsRef(rebind.Source) ? WriteEffects.Referents(rebind.Source) : [rebind.Source];
                    unseen.UnionWith(locations.Select(Referenced).OfType<object>());

                    break;

                case LocalDeclarationStatement { Local: { IsRef: true } alias, Initializer: var aliased } when BodyHolders.Named(aliased) is null:
                    if(aliased is not null && BodyHolders.ReturnsRef(aliased))
                    {
                        unseen.UnionWith(WriteEffects.Referents(aliased).Where(place => BodyHolders.Named(place) is null).Select(Referenced).OfType<object>());
                        break;
                    }

                    _ = unseen.Add(alias);
                    if(Referenced(aliased) is { } target)
                    {
                        _ = unseen.Add(target);
                    }

                    break;
            }
        }

        return unseen;
    }

    private static void AddByRef(HashSet<object> unseen, Expression site)
    {
        foreach(var source in WriteEffects.Writable(site))
        {
            if(BodyHolders.Named(source) is null && Referenced(source) is { } passed)
            {
                _ = unseen.Add(passed);
            }
        }
    }

    private static object? Referenced(Expression? expression)
    {
        return SourcePlace.Of(expression).Referenced;
    }
}