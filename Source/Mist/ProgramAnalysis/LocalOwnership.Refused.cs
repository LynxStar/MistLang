using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis;

internal sealed partial class LocalOwnership
{
    private readonly HashSet<LocalVariable> refusedSources = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// A binding whose one source another rule already refuses -- a narrowing nothing proves owned (MIST0566), an owned
    /// member a pattern binds apart from its parent (MIST0591), a loop over a .NET result (MIST0597) or over a collection
    /// whose instantiation is refused (MIST0536, MIST0538) -- counts as owned for its users, so the refusal is the only report.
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
            var refused = site.Nested
                ? PatternBindings.Role(site, Temporaries.Of(site.Scrutinee, alias => referents.GetValueOrDefault(alias)), PatternBindings.DeclarationRefused(site)) == PatternRole.Member
                : site.Pattern is TypeTestPattern && (HandOuts.Unproven(site.Scrutinee.Type, site.Binding.Type, OwnedSlots.Clones, interner: null)
                    || HandOuts.RefusedSource(site.Scrutinee, OwnedSlots.Clones));

            if(refused)
            {
                _ = refusedSources.Add(site.Binding);
            }
        }

        foreach(var loop in nodes.OfType<ForEachStatement>())
        {
            if(OwnedTypes.IsOwnedValue(loop.Variable.Type, OwnedSlots.Clones) && (ClrBoundary.RefusedResult(loop.Collection, OwnedSlots.Clones)
                || OwnedTypeArguments.RefusesWithin(loop.Collection.Type, OwnedSlots.Clones) || ClrBoundary.RefusedElement(loop, OwnedSlots.Clones)))
            {
                _ = refusedSources.Add(loop.Variable);
            }
        }
    }
}