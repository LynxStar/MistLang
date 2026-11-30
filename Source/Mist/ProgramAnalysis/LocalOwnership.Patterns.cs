using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private readonly HashSet<LocalVariable> roleOwners = new(ReferenceEqualityComparer.Instance);

    public PatternSite? PatternOf(LocalVariable local)
    {
        return demands?.PatternOf(local);
    }

    public bool OwnsByRole(LocalVariable local)
    {
        return roleOwners.Contains(local);
    }

    /// <summary>
    /// A pattern variable leases its scrutinee at the tier the scrutinee is reached through, capped at borrowed (ownership-v3
    /// Requirement 10.1), wherever it is used after its lender is written, called borrowed or lent borrowed while it is in scope;
    /// elsewhere it keeps the tier its uses choose.
    /// </summary>
    private ThisTier? Patterned(LocalVariable local, ThisTier chosen, ThisTier source, InferenceUses uses)
    {
        return demands!.PatternOf(local) is null ? null : PatternBindings.Cap(uses.PatternUsedAfterLender.Contains(local) ? source : chosen);
    }

    /// <summary>
    /// A moving binding, and one over a temporary nothing else holds, owns what it binds by its role (ownership-v3
    /// Requirements 10.2 and 10.3): neither is an inference candidate.
    /// </summary>
    private void Own(IReadOnlyList<object> nodes)
    {
        var referents = new Dictionary<LocalVariable, Expression>(ReferenceEqualityComparer.Instance);
        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            if(declaration is { Local: { IsRef: true, Parameter: null } alias, Initializer: { } initializer })
            {
                _ = referents.TryAdd(alias, initializer);
            }
        }

        Expression? referent(LocalVariable alias)
        {
            return referents.GetValueOrDefault(alias);
        }

        roleOwners.UnionWith(PatternBindings.Sites(nodes).Where(site => PatternBindings.OwnedByRole(site, referent)).Select(site => site.Binding));
    }
}