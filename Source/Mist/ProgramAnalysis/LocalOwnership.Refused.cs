using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private readonly HashSet<LocalVariable> refusedSources = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// An owned member a pattern binds apart from its parent, which <see cref="PatternRole.Member"/> refuses (MIST0591), counts
    /// as owned for its users.
    /// </summary>
    public bool RefusedSource(LocalVariable local)
    {
        return refusedSources.Contains(local);
    }

    private void Refuse(IReadOnlyList<object> nodes)
    {
        var referents = new Dictionary<LocalVariable, Expression>(ReferenceEqualityComparer.Instance);
        foreach(var declaration in nodes.OfType<LocalDeclarationStatement>())
        {
            if(declaration is { Local: { IsRef: true, Parameter: null } alias, Initializer: { } initializer })
            {
                _ = referents.TryAdd(alias, initializer);
            }
        }

        foreach(var site in PatternBindings.Sites(nodes))
        {
            if(site.Nested && PatternBindings.Role(site, Temporaries.Of(site.Scrutinee, alias => referents.GetValueOrDefault(alias))) == PatternRole.Member)
            {
                _ = refusedSources.Add(site.Binding);
            }
        }
    }
}