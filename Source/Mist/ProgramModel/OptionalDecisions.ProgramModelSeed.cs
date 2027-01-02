using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel;

public enum OptionalReceiverForm
{
    Ordinary,
    Unknown,
    UnknownValue,
    Captured,
    Parameter,
    Error,
    NotProjected
}

public interface IOptionalTypeFacts
{
    IUnionType? Union(IMistType entity);
    IMistType Definition(IMistType entity);
    bool IsNonSourceDeclared(IMistType definition);
    OptionalReceiverForm Form(IMistType entity);
    IMistType MissingPresent();
}

public static class OptionalDecisions
{
    public static bool IsVoid(IMistType entity)
    {
        return string.Equals(entity.FullyQualifiedName, "Standard.Void", StringComparison.Ordinal);
    }

    public static bool ContainsVoid(IMistType entity, IOptionalTypeFacts facts)
    {
        return facts.Union(entity) is IUnionType union && HasVoid(union);
    }

    public static bool IsOptional(IMistType entity, IOptionalTypeFacts facts)
    {
        return facts.Union(entity) is IUnionType union && union.Constituents.Count == 2 && HasVoid(union);
    }

    public static bool AdmitsConditionalAccess(IMistType entity, IOptionalTypeFacts facts)
    {
        var definition = facts.Definition(entity);
        return ContainsVoid(entity, facts)
            || facts.Form(entity) != OptionalReceiverForm.Ordinary
            || facts.IsNonSourceDeclared(definition);
    }

    public static IMistType? InnerType(IMistType entity, IOptionalTypeFacts facts)
    {
        if(IsOptional(entity, facts) && facts.Union(entity) is IUnionType union)
        {
            foreach(var constituent in union.Constituents)
            {
                if(!IsVoid(constituent))
                {
                    return constituent;
                }
            }

            return facts.MissingPresent();
        }

        return null;
    }

    public static IReadOnlyList<IMistType>? LiftConstituents(IMistType entity, IMistType voidType, IOptionalTypeFacts facts)
    {
        if(facts.Form(entity) == OptionalReceiverForm.Error || IsVoid(entity) || ContainsVoid(entity, facts))
        {
            return null;
        }

        var pair = new List<IMistType>(2);
        pair.Add(entity);
        pair.Add(voidType);
        IReadOnlyList<IMistType> selected = pair;
        return selected;
    }

    public static IReadOnlyList<IMistType>? NonVoidConstituents(IMistType entity, IOptionalTypeFacts facts)
    {
        if(facts.Union(entity) is IUnionType union && ContainsVoid(union, facts))
        {
            var rest = new List<IMistType>();
            foreach(var constituent in union.Constituents)
            {
                if(!IsVoid(constituent))
                {
                    rest.Add(constituent);
                }
            }

            if(rest.Count > 0)
            {
                IReadOnlyList<IMistType> selected = rest;
                return selected;
            }
        }

        return null;
    }

    private static bool HasVoid(IUnionType union)
    {
        foreach(var constituent in union.Constituents)
        {
            if(IsVoid(constituent))
            {
                return true;
            }
        }

        return false;
    }
}