using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// An extension block has no accessibility of its own, so its members answer for theirs alone; its receiver is left
/// out because no requirement judges it. A newtype exposes its source only through a conversion the backend writes.
/// </summary>
internal static class Exposures
{
    public static IEnumerable<Exposure> Of(MistType type)
    {
        var reach = Declarations.Effective(type);
        var node = type is DeclaredType declared ? Declarations.NodeOf(declared) : null;
        var site = new ExposureSite(type, type.Assembly, node, reach, "type", type.Name);

        return type switch
        {
            TypeAlias { AliasedType: { } aliased } alias => OfConstraints(alias.TypeParametersList, site with { Kind = "type alias" })
                .Prepend(new Exposure(site with { Kind = "type alias" }, "aliased type", aliased)),
            Newtype { SourceType: { } source } => [new Exposure(site with { Kind = "newtype" }, "source type", source)],
            MemberType member => OfMemberType(member, site),
            _ => [],
        };
    }

    public static IEnumerable<Exposure> Of(ExtensionBlock block, MistAssembly? assembly)
    {
        var site = Site(block, assembly);

        return block.MethodsList.SelectMany(method => OfMethod(method, site))
            .Concat(block.PropertiesList.Select(property => OfProperty(property, site)));
    }

    public static IEnumerable<Exposure> Of(ExtensionBlock block, Method method)
    {
        return OfMethod(method, Site(block, assembly: null));
    }

    public static IEnumerable<Exposure> Of(ExtensionBlock block, Property property)
    {
        return [OfProperty(property, Site(block, assembly: null))];
    }

    private static ExposureSite Site(ExtensionBlock block, MistAssembly? assembly)
    {
        return new ExposureSite(null, assembly, null, Accessibility.Public, "extension", block.ReceiverParameterName);
    }

    private static IEnumerable<Exposure> OfMemberType(MemberType type, ExposureSite site)
    {
        if(type is ConcreteType { BaseType: { } baseType })
        {
            yield return new Exposure(site, "base type", baseType);
        }

        if(type is ConcreteType { NewtypeDeclaration: { } declaration, CloneSourceType: { } source } clone && clone.CastOperatorsList.Exists(ConvertsWithSource))
        {
            yield return new Exposure(site with { At = declaration, Kind = "newtype", Reach = ExposureDomains.IsConfinedByStruct(clone) ? Accessibility.Private : site.Reach }, "source type", source);
        }

        if(type is AbstractType abstractType)
        {
            var extending = site with { Kind = "abstract type" };

            foreach(var extended in type.BaseAbstractTypes)
            {
                yield return new Exposure(extending, "base type", extended);
            }

            foreach(var exposure in OfConstraints(abstractType.TypeSlotsList, extending))
            {
                yield return exposure;
            }
        }

        var members = OfConstraints(type.TypeParametersList, site)
            .Concat(type.EnumerateDelegates().SelectMany(method => OfMethod(method, site)))
            .Concat(type.PropertiesList.Select(property => OfProperty(property, site)))
            .Concat(type.IndexersList.SelectMany(indexer => OfIndexer(indexer, site)));

        foreach(var exposure in members)
        {
            yield return exposure;
        }

        foreach(var field in (type as ConcreteType)?.FieldsList ?? [])
        {
            yield return new Exposure(site.Member(field.DeclarationNode, field.Modifiers, "field", field.Name), "field type", field.Type);
        }
    }

    private static bool ConvertsWithSource(CastOperator conversion)
    {
        return conversion.IsWritten && (conversion.CopiesClone || conversion.ClonesThrough is not null);
    }

    private static IEnumerable<Exposure> OfMethod(Method method, ExposureSite declaring)
    {
        var site = declaring.Member(method.DeclarationNode, method.Modifiers, method is Constructor ? "constructor" : "method", method.Name);

        if(method is not Constructor)
        {
            yield return new Exposure(site, "return type", method.ReturnType);
        }

        foreach(var exposure in OfParameters(method.ParametersList, site).Concat(OfConstraints(method.TypeParametersList, site)))
        {
            yield return exposure;
        }
    }

    private static Exposure OfProperty(Property property, ExposureSite declaring)
    {
        return new Exposure(declaring.Member(property.DeclarationNode, property.Modifiers, "property", property.Name), "property type", property.Type);
    }

    private static IEnumerable<Exposure> OfIndexer(Indexer indexer, ExposureSite declaring)
    {
        var site = declaring.Member(indexer.DeclarationNode, indexer.Modifiers, "indexer", "this");
        return OfParameters(indexer.ParametersList, site).Prepend(new Exposure(site, "indexer type", indexer.Type));
    }

    private static IEnumerable<Exposure> OfParameters(IEnumerable<Parameter> parameters, ExposureSite site)
    {
        return parameters.Select(parameter => new Exposure(site, "parameter type", parameter.Type));
    }

    private static IEnumerable<Exposure> OfConstraints(IEnumerable<TypeParameter> parameters, ExposureSite site)
    {
        foreach(var constraint in parameters.SelectMany(parameter => parameter.ConstraintsList))
        {
            IEnumerable<IMistType> named = constraint switch
            {
                TypeConstraint bound => [bound.ConstraintType],
                ConstructorConstraint signature => signature.ParameterTypes,
                _ => [],
            };

            foreach(var type in named)
            {
                yield return new Exposure(site, "constraint type", type);
            }
        }
    }
}

internal sealed record ExposureSite(
    MistType? Owner, MistAssembly? Assembly, SyntaxNode? At, Accessibility Reach, string Kind, string Name, Accessibility? Declared = null)
{
    public ExposureSite Member(SyntaxNode? at, MemberModifiers modifiers, string kind, string name)
    {
        return this with { At = at, Reach = Declarations.Narrowest(modifiers.Accessibility, Reach), Kind = kind, Name = name, Declared = modifiers.Accessibility };
    }
}

internal sealed record Exposure(ExposureSite By, string Position, IMistType Exposed)
{
    public bool IsRefused => By.At is not null
        && (!Declarations.IsAtLeast(Declarations.Effective(Exposed), By.Reach) || !ExposureDomains.Covers(Exposed, By))
        && AccessDomains.Reaches(By.Owner, By.Assembly, Exposed);
}