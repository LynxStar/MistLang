using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Types;

internal interface INamespaceLevel
{
    string NamespaceName { get; }
}

internal interface IParameterKinds
{
    bool IsValueSlot(ITypeParameter parameter);
}

internal interface IRegistrationSite : IProjectionRegistry, IParameterKinds
{
    INamespaceLevel Enter(INamespaceLevel parent, string namespaceName);
    void EnsureNamespace(string namespaceName);
    void DeferExtension(ExtensionBlockDeclarationNode declaration, INamespaceLevel level);
    void DeferConformance(WithDeclarationNode declaration, INamespaceLevel level);
    void Publish(IMistType declared);
    BodyTypeTypeDeclarationNode Wrap(TypeBodyDeclarationNode body);
    IMistType Class(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration);
    IMistType Struct(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration);
    IMistType Abstract(string name, INamespaceLevel level, IMistType? declaringType, BodyTypeTypeDeclarationNode declaration);
    IMistType Enum(string name, INamespaceLevel level, IMistType? declaringType, EnumDeclarationNode declaration);
    IMistType Newtype(string name, INamespaceLevel level, IMistType? declaringType, NewtypeDeclarationNode declaration);
    IMistType Alias(string name, INamespaceLevel level, IMistType? declaringType, TypeAliasDeclarationNode declaration);
    void UnexpectedKeyword(TypeKeywordNode keyword);
    void RefuseDeclaration(TypeDeclarationNode declaration);
    void Populate(IMistType declared, TypeParameterListNode parameters);
    void Stamp(IMistType declared);
    void MarkIntrinsic(IMistType declared);
    SyntaxNode? DeclarationOf(IMistType declared);
    bool Register(IMistType declared);
    void RefuseDuplicate(IMistType declared, SyntaxNode declaration);
    void RefuseExternalDuplicate(IMistType declared);
    void RefuseParameterName(SyntaxNode declaration, ITypeParameter parameter, IMistType declaringType);
    void Attach(IMistType nested, IMistType declaringType);
    void Collect(IMistType declared);
}

internal static class TypeRegistration
{
    public static void Run(CompilationUnitNode unit, INamespaceLevel file, INamespaceLevel own, IRegistrationSite site)
    {
        foreach(var item in unit.Items)
        {
            if(item is TypeItemTopLevelItemNode entry)
            {
                Declare(entry.TypeDeclaration, own, true, site);
            }
            else if(item is ExtensionItemTopLevelItemNode extended)
            {
                Defer(extended.ExtensionDeclaration, own, site);
            }
            else if(item is WithItemTopLevelItemNode conformance)
            {
                site.EnsureNamespace(own.NamespaceName);
                site.DeferConformance(conformance.WithDeclaration, own);
            }
            else if(item is NamespaceItemTopLevelItemNode nested)
            {
                // A block is a sibling of the file's own namespace, not a child: it sees the file's
                // top-level items through the file level and the rest of that namespace not at all.
                if(nested.NamespaceDeclaration is BlockNamespaceNamespaceDeclarationNode block)
                {
                    Enter(block, file, site);
                }
                else if(nested.NamespaceDeclaration is FileScopedNamespaceNamespaceDeclarationNode scoped)
                {
                    foreach(var member in scoped.Body)
                    {
                        Walk(member, own, true, site);
                    }
                }
            }
        }
    }

    private static void Enter(BlockNamespaceNamespaceDeclarationNode block, INamespaceLevel parent, IRegistrationSite site)
    {
        var level = site.Enter(parent, BlockNamespaceName.Build(block, parent.NamespaceName));
        foreach(var member in block.Body)
        {
            Walk(member, level, false, site);
        }
    }

    private static void Walk(NamespaceBodyItemNode item, INamespaceLevel level, bool isFilesOwn, IRegistrationSite site)
    {
        if(item is NamespaceTypeItemNamespaceBodyItemNode entry)
        {
            Declare(entry.TypeDeclaration, level, isFilesOwn, site);
        }
        else if(item is NamespaceExtensionItemNamespaceBodyItemNode extended)
        {
            Defer(extended.ExtensionDeclaration, level, site);
        }
        else if(item is NamespaceNamespaceItemNamespaceBodyItemNode nested
            && nested.NamespaceDeclaration is BlockNamespaceNamespaceDeclarationNode block)
        {
            Enter(block, level, site);
        }
    }

    private static void Defer(ExtensionBlockDeclarationNode declaration, INamespaceLevel level, IRegistrationSite site)
    {
        site.EnsureNamespace(level.NamespaceName);
        site.DeferExtension(declaration, level);
    }

    private static void Declare(TypeDeclarationNode declaration, INamespaceLevel level, bool isFilesOwn, IRegistrationSite site)
    {
        IMistType? declared = null;
        if(declaration is BodyTypeTypeDeclarationNode body)
        {
            declared = Body(body, level, null, site);
        }
        else if(declaration is EnumTypeTypeDeclarationNode enumeration)
        {
            declared = Enum(enumeration.EnumDeclaration, level, null, site);
        }
        else if(declaration is NewtypeTypeTypeDeclarationNode wrapper)
        {
            declared = Newtype(wrapper.NewtypeDeclaration, level, null, site);
        }
        else if(declaration is TypeAliasTypeTypeDeclarationNode alias)
        {
            declared = Alias(alias.TypeAliasDeclaration, level, null, site);
        }
        else
        {
            site.RefuseDeclaration(declaration);
        }

        if(isFilesOwn && declared is IMistType published)
        {
            site.Publish(published);
        }
    }

    private static IMistType? Body(BodyTypeTypeDeclarationNode declaration, INamespaceLevel level, IMistType? declaringType, IRegistrationSite site)
    {
        var body = declaration.TypeBody;
        var name = GenericName(body.Name.Lexeme, body.TypeParams);
        IMistType? created = null;
        if(body.Keyword is ClassKeywordTypeKeywordNode)
        {
            created = site.Class(name, level, declaringType, declaration);
        }
        else if(body.Keyword is StructKeywordTypeKeywordNode)
        {
            created = site.Struct(name, level, declaringType, declaration);
        }
        else if(body.Keyword is AbstractKeywordTypeKeywordNode)
        {
            created = site.Abstract(name, level, declaringType, declaration);
        }
        else if(declaringType is null)
        {
            site.UnexpectedKeyword(body.Keyword);
        }

        if(created is IMistType declared)
        {
            Complete(declared, body.TypeParams, level, declaringType, site);
            if(body.Projection is not null)
            {
                Project(declared, declaration, level, site);
            }

            Nest(body, level, declared, site);
        }

        return created;
    }

    private static IMistType Enum(EnumDeclarationNode declaration, INamespaceLevel level, IMistType? declaringType, IRegistrationSite site)
    {
        var declared = site.Enum(declaration.Name.Lexeme, level, declaringType, declaration);
        Complete(declared, null, level, declaringType, site);
        return declared;
    }

    private static IMistType Newtype(NewtypeDeclarationNode declaration, INamespaceLevel level, IMistType? declaringType, IRegistrationSite site)
    {
        var declared = site.Newtype(GenericName(declaration.Name.Lexeme, declaration.TypeParams), level, declaringType, declaration);
        Complete(declared, declaration.TypeParams, level, declaringType, site);
        return declared;
    }

    private static IMistType Alias(TypeAliasDeclarationNode declaration, INamespaceLevel level, IMistType? declaringType, IRegistrationSite site)
    {
        var declared = site.Alias(GenericName(declaration.Name.Lexeme, declaration.TypeParams), level, declaringType, declaration);
        Complete(declared, declaration.TypeParams, level, declaringType, site);
        return declared;
    }

    private static void Nest(TypeBodyDeclarationNode body, INamespaceLevel level, IMistType declaringType, IRegistrationSite site)
    {
        if(body.Members.IsDefault)
        {
            return;
        }

        foreach(var member in body.Members)
        {
            if(member is NestedBodyTypeMemberMemberDeclarationNode nested)
            {
                _ = Body(site.Wrap(nested.NestedBody), level, declaringType, site);
            }
            else if(member is NestedEnumMemberMemberDeclarationNode enumeration)
            {
                _ = Enum(enumeration.NestedEnum, level, declaringType, site);
            }
            else if(member is NestedNewtypeMemberMemberDeclarationNode wrapper)
            {
                _ = Newtype(wrapper.NestedNewtype, level, declaringType, site);
            }
            else if(member is NestedTypeAliasMemberMemberDeclarationNode alias)
            {
                _ = Alias(alias.NestedTypeAlias, level, declaringType, site);
            }
        }
    }

    private static void Project(IMistType source, BodyTypeTypeDeclarationNode declaration, INamespaceLevel level, IRegistrationSite site)
    {
        if(ProjectionVariants.Slot(source, site) is ITypeParameter slot)
        {
            foreach(var variant in ProjectionVariants.Plan(declaration.TypeBody, slot.Name))
            {
                var declared = site.Variant(source, variant, variant.NameOf(source.Name), level, declaration);
                Complete(declared, declaration.TypeBody.TypeParams, level, null, site);
                Nest(declaration.TypeBody, level, declared, site);
            }
        }
        else
        {
            site.RefuseProjection(declaration);
        }
    }

    private static void Complete(
        IMistType declared, TypeParameterListNode? parameters, INamespaceLevel level, IMistType? declaringType, IRegistrationSite site)
    {
        if(parameters is TypeParameterListNode written)
        {
            site.Populate(declared, written);
        }

        site.Stamp(declared);
        var declaration = site.DeclarationOf(declared);
        if(declared is IConcreteType && declaration is BodyTypeTypeDeclarationNode body
            && new WrittenModifiers(body.TypeBody, body.TypeBody.Modifiers).IsIntrinsic)
        {
            site.MarkIntrinsic(declared);
        }

        if(!site.Register(declared))
        {
            if(declaration is SyntaxNode repeated)
            {
                site.RefuseDuplicate(declared, repeated);
            }
            else
            {
                site.RefuseExternalDuplicate(declared);
            }
        }

        site.EnsureNamespace(level.NamespaceName);
        if(declaringType is IMistType owner)
        {
            if(declaration is SyntaxNode named && NamedLike(declared, owner, site) is ITypeParameter parameter)
            {
                site.RefuseParameterName(named, parameter, owner);
            }

            site.Attach(declared, owner);
        }
        else
        {
            site.Collect(declared);
        }
    }

    public static ITypeParameter? NamedLike(IMistType nested, IMistType owner, IParameterKinds kinds)
    {
        if(nested is ITypeAlias)
        {
            return null;
        }

        if(owner is IMemberType holder)
        {
            var name = TypeSpelling.StripArity(nested.Name);
            foreach(var parameter in holder.TypeParameters)
            {
                if(!kinds.IsValueSlot(parameter) && parameter.Name == name)
                {
                    return parameter;
                }
            }
        }

        return null;
    }

    public static string GenericName(string name, TypeParameterListNode? parameters)
    {
        if(parameters is TypeParameterListNode list)
        {
            return $"{name}<{new string(',', list.TypeParameters.Length)}>";
        }

        return name;
    }
}