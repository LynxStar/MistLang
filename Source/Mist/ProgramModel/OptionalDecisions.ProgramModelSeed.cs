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
    IUnionType? Union(IMistType type);
    IMistType Definition(IMistType type);
    bool IsNonSourceDeclared(IMistType definition);
    OptionalReceiverForm Form(IMistType type);
}

public static class OptionalDecisions
{
    public static bool IsVoid(IMistType type)
    {
        return string.Equals(type.FullyQualifiedName, "Standard.Void", StringComparison.Ordinal);
    }

    public static bool ContainsVoid(IMistType type, IOptionalTypeFacts facts)
    {
        return facts.Union(type) is IUnionType union && HasVoid(union);
    }

    public static bool IsOptional(IMistType type, IOptionalTypeFacts facts)
    {
        return facts.Union(type) is IUnionType union && union.Constituents.Count == 2 && HasVoid(union);
    }

    public static bool AdmitsConditionalAccess(IMistType type, IOptionalTypeFacts facts)
    {
        var definition = facts.Definition(type);
        return ContainsVoid(type, facts)
            || facts.Form(type) != OptionalReceiverForm.Ordinary
            || facts.IsNonSourceDeclared(definition);
    }

    public static IMistType? InnerType(IMistType type, IOptionalTypeFacts facts)
    {
        if(!IsOptional(type, facts))
        {
            return null;
        }

        var union = facts.Union(type)!;
        foreach(var constituent in union.Constituents)
        {
            if(!IsVoid(constituent))
            {
                return constituent;
            }
        }

        throw new InvalidOperationException("Sequence contains no matching element");
    }

    public static IReadOnlyList<IMistType>? LiftConstituents(IMistType type, IMistType voidType, IOptionalTypeFacts facts)
    {
        if(facts.Form(type) == OptionalReceiverForm.Error || IsVoid(type) || ContainsVoid(type, facts))
        {
            return null;
        }

        return new IMistType[] { type, voidType };
    }

    public static IReadOnlyList<IMistType>? NonVoidConstituents(IMistType type, IOptionalTypeFacts facts)
    {
        if(facts.Union(type) is not IUnionType union || !ContainsVoid(union, facts))
        {
            return null;
        }

        var rest = new List<IMistType>();
        foreach(var constituent in union.Constituents)
        {
            if(!IsVoid(constituent))
            {
                rest.Add(constituent);
            }
        }

        return rest.Count == 0 ? null : rest;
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