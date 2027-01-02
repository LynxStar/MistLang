using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed partial class AbstractTypeBuilder
{
    private sealed class Site(AbstractTypeBuilder builder, AbstractType typeDef) : IAbstractDeclarationSite
    {
        private BodyTypeTypeDeclarationNode Declaration => (BodyTypeTypeDeclarationNode)typeDef.DeclarationNode!;

        public void ResolveBases()
        {
            builder.BaseTypeResolver.Resolve(Declaration, typeDef);
        }

        public MemberModifiers ReadModifiers()
        {
            return ModifierBuilder.Build(Declaration.TypeBody, builder.Context.Diagnostics, typeDef.DeclaringType);
        }

        public void BindAttributes()
        {
            builder.Context.Attributes.Build(Declaration.TypeBody.Attributes, typeDef.DeclaredAttributesList, typeDef.Scope);
        }

        public void SetModifiers(MemberModifiers modifiers)
        {
            typeDef.Modifiers = modifiers;
        }

        public void OpenRegion(PackedSpecifierNode packed, bool wholeType)
        {
            typeDef.PackedRegions.Add(PackedRegionBuilder.Create(packed, wholeType));
        }

        public void ResolveConstraints()
        {
            builder.ConstraintResolver.Resolve(Declaration.TypeBody.Constraints, typeDef.TypeParametersList, typeDef.Scope);
        }

        public void Slot(AssociatedTypeSlotDeclarationNode node)
        {
            builder.typeSlotBuilder.Resolve(node, typeDef);
        }

        public void Method(MethodDeclarationNode node)
        {
            builder.MethodBuilder.Resolve(node, typeDef);
        }

        public void Property(PropertyDeclarationNode node)
        {
            builder.PropertyBuilder.Resolve(node, typeDef);
        }

        public void Indexer(IndexerDeclarationNode node)
        {
            builder.IndexerBuilder.Resolve(node, typeDef);
        }

        public void Refuse(MemberDeclarationNode node)
        {
            builder.Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.MemberNotAllowedOnAbstract, node, null);
        }

        public void Unrecognized(MemberDeclarationNode node)
        {
            throw new InvalidOperationException($"Unrecognized member declaration node: {node.GetType().Name}");
        }
    }
}