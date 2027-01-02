using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Types;

internal interface ITypeAliasEntities
{
    TypeAliasDeclarationNode Declaration(ITypeAlias alias);
    IMistType FailureType();
    void ReportCycle(ITypeAlias alias);
    void Complete(ITypeAlias alias, IMistType target);
    void MarkFailed(ITypeAlias alias);
    void ResolveModifiers(ITypeAlias alias);
    void ResolveConstraints(ITypeAlias alias);
    IMistType BindTarget(ITypeAlias alias, SingleTypeRefNode? target, Func<IMistType> resolve);
    TypeResolution Resolve(ITypeAlias alias, SingleTypeRefNode written);
    IMistType Refine(ITypeAlias alias, IMistType baseType, RefinementPredicateNode refinement);
    IMistType Unite(ITypeAlias alias, IReadOnlyList<IMistType> constituents, RefinableTypeExpressionNode written);
}

internal sealed class TypeAliasConstruction(ITypeAliasEntities entities)
{
    private readonly HashSet<ITypeAlias> building = [];

    public bool Begin(ITypeAlias alias)
    {
        if(alias.AliasedType is not null)
        {
            return false;
        }

        if(building.Add(alias))
        {
            return true;
        }

        entities.ReportCycle(alias);
        entities.Complete(alias, entities.FailureType());
        entities.MarkFailed(alias);
        return false;
    }

    public void End(ITypeAlias alias)
    {
        _ = building.Remove(alias);
    }

    public void Build(ITypeAlias alias)
    {
        entities.ResolveModifiers(alias);
        entities.ResolveConstraints(alias);

        var written = entities.Declaration(alias).Type;
        var resolved = entities.BindTarget(alias, SubstitutionTarget(written), () => ResolveTarget(alias, written));

        if(alias.AliasedType is null)
        {
            entities.Complete(alias, resolved);
        }
    }

    public static SingleTypeRefNode? SubstitutionTarget(RefinableTypeExpressionNode written)
    {
        return written is { RefinableSingleTypeExprs.Length: 0, First.Refinement: null } ? Named(written.First.Type) : null;
    }

    private static SingleTypeRefNode? Named(SingleTypeRefNode written)
    {
        return written switch
        {
            NamedSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } => written,
            NestedGenericSingleTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null } => written,
            ParenthesizedTypeRefSingleTypeRefNode { ArrayRank: null, Optional: null, Inner: { SingleTypeRefs.Length: 0 } inner }
                => Named(inner.First),
            _ => null,
        };
    }

    private IMistType ResolveTarget(ITypeAlias alias, RefinableTypeExpressionNode written)
    {
        var first = ResolveConstituent(alias, written.First);
        if(written.RefinableSingleTypeExprs.Length == 0)
        {
            return first;
        }

        var constituents = new List<IMistType>(written.RefinableSingleTypeExprs.Length + 1) { first };
        foreach(var constituent in written.RefinableSingleTypeExprs)
        {
            constituents.Add(ResolveConstituent(alias, constituent));
        }

        return entities.Unite(alias, constituents, written);
    }

    private IMistType ResolveConstituent(ITypeAlias alias, RefinableSingleTypeExprNode written)
    {
        var resolution = entities.Resolve(alias, written.Type);
        if(resolution.IsFailed)
        {
            entities.MarkFailed(alias);
        }

        return written.Refinement is { } refinement ? entities.Refine(alias, resolution.Type, refinement) : resolution.Type;
    }
}