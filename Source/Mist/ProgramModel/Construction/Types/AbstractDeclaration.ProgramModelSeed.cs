using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Types;

internal interface IAbstractDeclarationSite
{
    void ResolveBases();
    MemberModifiers ReadModifiers();
    void BindAttributes();
    void SetModifiers(MemberModifiers modifiers);
    void OpenRegion(PackedSpecifierNode packed, bool wholeType);
    void ResolveConstraints();
    void Slot(AssociatedTypeSlotDeclarationNode node);
    void Method(MethodDeclarationNode node);
    void Property(PropertyDeclarationNode node);
    void Indexer(IndexerDeclarationNode node);
    void Refuse(MemberDeclarationNode node);
    void Unrecognized(MemberDeclarationNode node);
}

internal sealed class AbstractDeclaration
{
    private readonly HashSet<IAbstractType> prepared;

    public AbstractDeclaration(IEqualityComparer<IAbstractType> identity)
    {
        prepared = new HashSet<IAbstractType>(identity);
    }

    public void Prepare(IAbstractType owner, TypeDeclarationNode? declaration, IAbstractDeclarationSite site)
    {
        if(declaration is BodyTypeTypeDeclarationNode body)
        {
            if(!prepared.Add(owner))
            {
                return;
            }

            site.ResolveBases();
            var modifiers = site.ReadModifiers();
            site.BindAttributes();
            site.SetModifiers(modifiers);
            if(body.TypeBody.Packed is PackedSpecifierNode packed)
            {
                site.OpenRegion(packed, true);
            }

            for(var i = 0; i < body.TypeBody.Members.Length; i++)
            {
                if(body.TypeBody.Members[i] is PackedGroupMemberMemberDeclarationNode group)
                {
                    site.OpenRegion(group.PackedGroup.Packed, false);
                }
            }

            site.ResolveConstraints();
            for(var i = 0; i < body.TypeBody.Members.Length; i++)
            {
                if(body.TypeBody.Members[i] is AssociatedTypeMemberMemberDeclarationNode slot)
                {
                    site.Slot(slot.AssociatedType);
                }
            }
        }
    }

    public void Build(IAbstractType owner, BodyTypeTypeDeclarationNode declaration, IAbstractDeclarationSite site)
    {
        Prepare(owner, declaration, site);
        var body = declaration;
        for(var i = 0; i < body.TypeBody.Members.Length; i++)
        {
            Resolve(body.TypeBody.Members[i], site);
        }
    }

    public static void Resolve(MemberDeclarationNode member, IAbstractDeclarationSite site)
    {
        if(member is MethodMemberMemberDeclarationNode method)
        {
            site.Method(method.Method);
        }
        else if(member is PropertyMemberMemberDeclarationNode property)
        {
            site.Property(property.Property);
        }
        else if(member is IndexerMemberMemberDeclarationNode indexer)
        {
            site.Indexer(indexer.Indexer);
        }
        else if(member is AssociatedTypeMemberMemberDeclarationNode
            or NestedBodyTypeMemberMemberDeclarationNode or NestedEnumMemberMemberDeclarationNode
            or NestedNewtypeMemberMemberDeclarationNode or NestedTypeAliasMemberMemberDeclarationNode
            or PackedGroupMemberMemberDeclarationNode or PackedSkipMemberMemberDeclarationNode)
        {
            return;
        }
        else if(member is FieldMemberMemberDeclarationNode or ConstructorMemberMemberDeclarationNode
            or CastOperatorMemberMemberDeclarationNode or OperatorMemberMemberDeclarationNode
            or DefaultBlockMemberMemberDeclarationNode)
        {
            site.Refuse(member);
        }
        else
        {
            site.Unrecognized(member);
        }
    }
}