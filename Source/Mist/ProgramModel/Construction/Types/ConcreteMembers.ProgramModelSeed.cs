using Mist.Generated;

namespace Mist.ProgramModel.Construction.Types;

internal interface IConcreteMemberSite : IDefaultEntrySite
{
    int OpenRegion(PackedSpecifierNode packed, bool wholeType);
    void Pack(int region, MemberDeclarationNode member);
    void Field(FieldDeclarationNode node);
    void Property(PropertyDeclarationNode node);
    void Indexer(IndexerDeclarationNode node);
    void Method(MethodDeclarationNode node);
    void RecordEntryPoint();
    void Constructor(ConstructorDeclarationNode node);
    void Operator(OperatorDeclarationNode node);
    void CastOperator(CastOperatorDeclarationNode node);
    void RefuseTypeSlot(AssociatedTypeMemberMemberDeclarationNode member);
    void Unrecognized(MemberDeclarationNode member);
}

internal static class ConcreteMembers
{
    public static void Build(TypeBodyDeclarationNode body, IConcreteMemberSite site)
    {
        int? whole = null;
        if(body.Packed is PackedSpecifierNode packed)
        {
            whole = site.OpenRegion(packed, true);
        }

        for(var i = 0; i < body.Members.Length; i++)
        {
            var member = body.Members[i];
            if(member is PackedGroupMemberMemberDeclarationNode group)
            {
                var region = site.OpenRegion(group.PackedGroup.Packed, false);
                for(var j = 0; j < group.PackedGroup.Members.Length; j++)
                {
                    var entry = group.PackedGroup.Members[j];
                    Resolve(entry, site);
                    site.Pack(region, entry);
                }
            }
            else
            {
                Resolve(member, site);
                if(whole is int region)
                {
                    site.Pack(region, member);
                }
            }
        }
    }

    private static void Resolve(MemberDeclarationNode member, IConcreteMemberSite site)
    {
        if(member is FieldMemberMemberDeclarationNode storage)
        {
            site.Field(storage.Field);
        }
        else if(member is PropertyMemberMemberDeclarationNode property)
        {
            site.Property(property.Property);
        }
        else if(member is IndexerMemberMemberDeclarationNode indexer)
        {
            site.Indexer(indexer.Indexer);
        }
        else if(member is MethodMemberMemberDeclarationNode method)
        {
            site.Method(method.Method);
            site.RecordEntryPoint();
        }
        else if(member is ConstructorMemberMemberDeclarationNode constructor)
        {
            site.Constructor(constructor.Constructor);
        }
        else if(member is OperatorMemberMemberDeclarationNode binary)
        {
            site.Operator(binary.Operator);
        }
        else if(member is CastOperatorMemberMemberDeclarationNode cast)
        {
            site.CastOperator(cast.CastOperator);
        }
        else if(member is DefaultBlockMemberMemberDeclarationNode block)
        {
            DefaultEntries.Build(block.DefaultBlock, site);
        }
        else if(member is AssociatedTypeMemberMemberDeclarationNode slot)
        {
            site.RefuseTypeSlot(slot);
        }
        else if(!IsBuiltElsewhere(member))
        {
            site.Unrecognized(member);
        }
    }

    public static bool IsBuiltElsewhere(MemberDeclarationNode member)
    {
        return member is PackedSkipMemberMemberDeclarationNode or PackedGroupMemberMemberDeclarationNode
            or NestedBodyTypeMemberMemberDeclarationNode or NestedEnumMemberMemberDeclarationNode
            or NestedNewtypeMemberMemberDeclarationNode or NestedTypeAliasMemberMemberDeclarationNode;
    }
}