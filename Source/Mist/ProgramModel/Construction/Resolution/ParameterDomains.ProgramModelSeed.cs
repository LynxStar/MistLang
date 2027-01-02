using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal interface IParameterDomains
{
    bool IsPack(ITypeParameter parameter);
    bool IsDependent(ITypeParameter parameter);
    int? PackLength(ITypeParameter parameter);
    bool HasPrimitive(ITypeParameter parameter);
    string? DomainName(ITypeParameter parameter);
    IMistType StandardType();
    IMistType ArrayOf(IMistType element, int? length);
    IMistType Primitive(ITypeParameter parameter);
    TypeResolution Lookup(ITypeParameter parameter, string name);
    TypeResolution ResolveNamed(ITypeParameter parameter, string name, SyntaxNode annotation);
    bool IsError(IMistType domain);
    void RecordFailure(ITypeParameter parameter, bool failed);
    void Expand(ITypeAlias alias);
    void Assign(ITypeParameter parameter, IMistType domain);
    bool IsPrimitive(IMistType domain);
    bool IsAdmitted(IMistType domain);
    void Reject(IMistType domain, SyntaxNode annotation);
}

internal readonly struct PendingDomain
{
    public IMistType Domain { get; }
    public SyntaxNode Annotation { get; }

    public PendingDomain(IMistType domain, SyntaxNode annotation)
    {
        Domain = domain;
        Annotation = annotation;
    }
}

internal sealed class ParameterDomains
{
    private readonly IParameterDomains facts;
    private readonly List<PendingDomain> pending;
    public bool IsSettled { get; private set; }

    public ParameterDomains(IParameterDomains facts, bool settled)
    {
        this.facts = facts;
        pending = new List<PendingDomain>();
        IsSettled = settled;
    }

    public void Resolve(ITypeParameter parameter, SyntaxNode? location)
    {
        var annotation = Annotation(parameter.Ordinal, location);
        var domain = Domain(parameter, annotation);
        if(facts.IsError(domain))
        {
            return;
        }

        facts.Assign(parameter, domain);
        if(annotation is SyntaxNode written && facts.IsDependent(parameter) && !facts.IsPack(parameter))
        {
            if(Underlying(domain) is IStructType structure && !facts.IsPrimitive(structure))
            {
                if(!IsSettled || Admits(domain, written))
                {
                    pending.Add(new PendingDomain(domain, written));
                }
            }
            else
            {
                _ = Admits(domain, written);
            }
        }
    }

    public void Settle()
    {
        IsSettled = true;
        var kept = 0;
        for(var i = 0; i < pending.Count; i++)
        {
            var entry = pending[i];
            if(Admits(entry.Domain, entry.Annotation))
            {
                pending[kept] = entry;
                kept++;
            }
        }

        pending.RemoveRange(kept, pending.Count - kept);
    }

    private bool Admits(IMistType domain, SyntaxNode annotation)
    {
        if(facts.IsAdmitted(domain))
        {
            return true;
        }

        facts.Reject(domain, annotation);
        return false;
    }

    private static IMistType Underlying(IMistType domain)
    {
        if(domain is IRefinedType refined)
        {
            return Underlying(refined.BaseType);
        }

        if(domain is ITypeAlias alias && alias.AliasedType is IMistType target)
        {
            return Underlying(target);
        }

        return domain;
    }

    public static SyntaxNode? Annotation(int ordinal, SyntaxNode? location)
    {
        if(Parameters(location) is TypeParameterListNode list && ordinal <= list.TypeParameters.Length)
        {
            var node = ParameterDeclarations.Slot(list, ordinal);
            if(node is NamedConstraintDependentTypeParameterTypeParameterNode named)
            {
                return named.ConstraintName;
            }

            if(node is DependentTypeParameterTypeParameterNode primitive)
            {
                return primitive.ValueType;
            }

            return node;
        }

        return location;
    }

    private static TypeParameterListNode? Parameters(SyntaxNode? location)
    {
        if(location is TypeParameterListNode list)
        {
            return list;
        }

        if(location is BodyTypeTypeDeclarationNode body)
        {
            return body.TypeBody.TypeParams;
        }

        if(location is TypeBodyDeclarationNode declaration)
        {
            return declaration.TypeParams;
        }

        if(location is TypeAliasDeclarationNode alias)
        {
            return alias.TypeParams;
        }

        if(location is NewtypeDeclarationNode wrapper)
        {
            return wrapper.TypeParams;
        }

        return null;
    }

    private IMistType Domain(ITypeParameter parameter, SyntaxNode? annotation)
    {
        if(facts.IsPack(parameter))
        {
            return facts.ArrayOf(facts.StandardType(), facts.PackLength(parameter));
        }

        if(facts.HasPrimitive(parameter))
        {
            return facts.Primitive(parameter);
        }

        if(facts.DomainName(parameter) is string name)
        {
            var resolution = Named(parameter, name, annotation);
            var domain = resolution.Type;
            facts.RecordFailure(parameter, facts.IsError(domain) && resolution.IsFailed);
            if(domain is ITypeAlias alias && alias.AliasedType is null)
            {
                facts.Expand(alias);
            }

            return domain;
        }

        return facts.StandardType();
    }

    private TypeResolution Named(ITypeParameter parameter, string name, SyntaxNode? annotation)
    {
        if(annotation is SyntaxNode written)
        {
            return facts.ResolveNamed(parameter, name, written);
        }

        return facts.Lookup(parameter, name);
    }
}