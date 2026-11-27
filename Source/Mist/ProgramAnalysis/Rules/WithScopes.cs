using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Rules;

internal sealed class WithScopes
{
    private readonly Dictionary<object, WithBlockStatement> enters = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, WithBlockStatement> leaves = new(ReferenceEqualityComparer.Instance);

    public static WithScopes Of(object root)
    {
        var scopes = new WithScopes();

        var locals = LocalOwnership.For(root);

        foreach(var scope in BodyWalker.DescendantsAndSelf(root).OfType<WithBlockStatement>())
        {
            var leaves = OwnershipAnalyzer.Selected(scope.Value).ToList();
            if(OwnershipAnalyzer.Resolved(scope.Value) is LocalReferenceExpression reference && Releases(reference.Local))
            {
                scopes.enters[scope.Value] = scope;
                scopes.leaves[scope.Body] = scope;
            }
            else if(leaves.Any(leaf => Place.Of(leaf) is { } place && Releases(place.Root)))
            {
                foreach(var leaf in leaves)
                {
                    scopes.enters[leaf] = scope;
                }

                scopes.leaves[scope.Body] = scope;
            }
            else if(scope.Binding is { } binding && Installs(binding) && !locals.IsView(scope.Value))
            {
                scopes.enters[scope] = scope;
                scopes.leaves[scope.Body] = scope;
            }
        }

        return scopes;
    }

    public WithBlockStatement? EnteredAt(object node)
    {
        return enters.GetValueOrDefault(node);
    }

    public WithBlockStatement? Leaving(Block body)
    {
        return leaves.GetValueOrDefault(body);
    }

    private static bool Installs(LocalVariable local)
    {
        return Releases(local) && !local.IsRef && local.Ownership is not (OwnershipKind.Frozen or OwnershipKind.Borrowed)
            && local.Parameter is not { Modifier: { IsRef: true } or { Ownership: OwnershipKind.Frozen or OwnershipKind.Borrowed } };
    }

    /// <summary>
    /// A with scope owns an owned value it installs that is not a lease, and releases it at its end when the type has a
    /// <c>Drop()</c>, which is what the emitter does (ownership-v3 Requirement 13.4).
    /// </summary>
    public static bool Releases(LocalVariable local)
    {
        return OwnedSlots.IsOwnedValue(local.Type) && PurityJudge.Drops(local.Type, awaitable: false).Any();
    }
}