using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class AbstractTypeBuilder : MemberTypeBuilder
{
    private readonly TypeSlotBuilder typeSlotBuilder;
    private readonly HashSet<AbstractType> prepared = [];

    public AbstractTypeBuilder(BuilderContext context, ScopeResolver scopeResolver)
        : base(context, scopeResolver)
    {
        typeSlotBuilder = new TypeSlotBuilder(context, ConstraintResolver);
    }

    public void Build(AbstractType typeDef)
    {
        Prepare(typeDef);
        var body = (BodyTypeTypeDeclarationNode)typeDef.DeclarationNode!;
        foreach(var member in body.TypeBody.Members)
        {
            ResolveMember(member, typeDef);
        }
    }

    public void Prepare(AbstractType typeDef)
    {
        if(typeDef.DeclarationNode is not BodyTypeTypeDeclarationNode body || !prepared.Add(typeDef))
        {
            return;
        }

        BaseTypeResolver.Resolve(body, typeDef);
        var modifiers = ModifierBuilder.Build(body.TypeBody, Context.Diagnostics, typeDef.DeclaringType);
        Context.Attributes.Build(body.TypeBody.Attributes, typeDef.DeclaredAttributesList, typeDef.Scope);

        typeDef.Modifiers = modifiers;
        if(body.TypeBody.Packed is { } packed)
        {
            typeDef.PackedRegions.Add(PackedRegionBuilder.Create(packed, true));
        }

        foreach(var group in body.TypeBody.Members.OfType<PackedGroupMemberMemberDeclarationNode>())
        {
            typeDef.PackedRegions.Add(PackedRegionBuilder.Create(group.PackedGroup.Packed, false));
        }

        ConstraintResolver.Resolve(body.TypeBody.Constraints, typeDef.TypeParametersList, typeDef.Scope);

        foreach(var member in body.TypeBody.Members)
        {
            if(member is AssociatedTypeMemberMemberDeclarationNode assocType)
            {
                typeSlotBuilder.Resolve(assocType.AssociatedType, typeDef);
            }
        }
    }

    private void ResolveMember(MemberDeclarationNode member, AbstractType typeDef)
    {
        switch(member)
        {
            case MethodMemberMemberDeclarationNode methodMember:
                MethodBuilder.Resolve(methodMember.Method, typeDef);
                break;

            case PropertyMemberMemberDeclarationNode propertyMember:
                PropertyBuilder.Resolve(propertyMember.Property, typeDef);
                break;

            case IndexerMemberMemberDeclarationNode indexerMember:
                IndexerBuilder.Resolve(indexerMember.Indexer, typeDef);
                break;

            case AssociatedTypeMemberMemberDeclarationNode:
                // Type slots are registered in Prepare.
                break;

            case NestedBodyTypeMemberMemberDeclarationNode:
            case NestedEnumMemberMemberDeclarationNode:
            case NestedNewtypeMemberMemberDeclarationNode:
            case NestedTypeAliasMemberMemberDeclarationNode:
                // Nested types are already registered.
                break;

            case PackedGroupMemberMemberDeclarationNode:
            case PackedSkipMemberMemberDeclarationNode:
                break;

            case FieldMemberMemberDeclarationNode:
            case ConstructorMemberMemberDeclarationNode:
            case CastOperatorMemberMemberDeclarationNode:
            case OperatorMemberMemberDeclarationNode:
            case DefaultBlockMemberMemberDeclarationNode:
                Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MemberNotAllowedOnAbstract, member, null);
                break;

            default:
                throw new InvalidOperationException($"Unrecognized member declaration node: {member.GetType().Name}");
        }
    }
}