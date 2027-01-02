using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed partial class ConcreteTypeBuilder
{
    private sealed class Site(ConcreteTypeBuilder builder, ConcreteType typeDef, BodyTypeTypeDeclarationNode declaration) : IConcreteSite
    {
        private Dictionary<string, TypeParameter>? targets;
        private List<DefaultEntry>? entries;
        private List<DefaultEntry>? nested;

        private ClassType Holder => (ClassType)typeDef.DeclaringType!;

        private ClassType Projected => (ClassType)typeDef;

        private CloneScope Clone => (CloneScope)typeDef.Scope.Parent!;

        public bool HolderIsProjected()
        {
            return typeDef is { DeclaringType: ClassType { DisciplineSlot: not null, IsOrdinaryProjection: false }, Scope: TypeScope };
        }

        public bool HolderNeedsCopy()
        {
            return CopyingMembers.NeedsCopy(Holder, declaration.TypeBody, builder.ScopeResolver);
        }

        public void BindHolderSlot()
        {
            ((TypeScope)typeDef.Scope).Copied = CopyingMembers.CopiedSlot(Holder);
        }

        public bool HolderCopiesElement()
        {
            return CopyingMembers.AccessOf(Holder) != CopyAccess.Never;
        }

        public void ResolveBases()
        {
            builder.BaseTypeResolver.Resolve(declaration, typeDef);
        }

        public MemberModifiers Modifiers()
        {
            return typeDef.Modifiers;
        }

        public void BindAttributes()
        {
            builder.Context.Attributes.Build(declaration.TypeBody.Attributes, typeDef.DeclaredAttributesList, typeDef.Scope);
        }

        public bool IsStandard()
        {
            return typeDef.Assembly.Kind == MistAssemblyKind.Standard;
        }

        public bool IsClone()
        {
            return typeDef.CloneSource is not null;
        }

        public void RefuseIntrinsic()
        {
            // Refused here rather than left to emission, which drops an intrinsic type and everything it
            // declares, so a call to one of its ordinary members fails against generated C#. The
            // member-level marker needs no separate check, the pairing rule already requiring an
            // intrinsic container (spec Req 5.6, 5.13 and 5.15).
            builder.Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicReservedForStandard, declaration.TypeBody, null, new NameValue(typeDef.Name));
        }

        public IReadOnlyList<IMistType>? CloneArguments()
        {
            return (typeDef.Scope.Parent as CloneScope)?.Arguments;
        }

        public IReadOnlyList<ITypeParameter> SourceParameters()
        {
            return Clone.Source.TypeParametersList;
        }

        public IReadOnlyList<ITypeParameter> Parameters()
        {
            return typeDef.TypeParametersList;
        }

        public void Rename(string name, ITypeParameter target)
        {
            _ = (targets ??= []).TryAdd(name, (TypeParameter)target);
        }

        public void ResolveRenamed()
        {
            builder.ConstraintResolver.ResolveRenamed(declaration.TypeBody.Constraints, targets ?? [], typeDef.Scope);
        }

        public ITypeParameter? SourceSlot()
        {
            return typeDef is ClassType && Clone.Source is ClassType source ? source.DisciplineSlot : null;
        }

        public void BindCloneDiscipline(IMistType argument)
        {
            ConcreteTypeBuilder.BindCloneDiscipline(Projected, argument);
        }

        public void ResolveConstraints()
        {
            builder.ConstraintResolver.Resolve(declaration.TypeBody.Constraints, typeDef.TypeParametersList, typeDef.Scope);
        }

        public ITypeParameter? DisciplineSlot()
        {
            return (typeDef as ClassType)?.DisciplineSlot;
        }

        public void BindStorageConditions()
        {
            foreach(var method in typeDef.MethodsList)
            {
                StorageConditionBinder.Bind(method, builder.Context.Diagnostics);
            }
        }

        public void ValidateSpreads()
        {
            SpreadMember.ValidateStems(typeDef, declaration, builder.Context.Diagnostics);
        }

        public bool IsProjection()
        {
            return Projected.ProjectionSource is not null;
        }

        public bool IsOrdinary()
        {
            return Projected.IsOrdinaryProjection;
        }

        public bool IsUndisciplined()
        {
            return Projected.IsUndisciplinedProjection;
        }

        public bool CopiesElement()
        {
            return CopyingMembers.AccessOf(Projected) != CopyAccess.Never;
        }

        public OwnershipKind Mode()
        {
            return Projected.ProjectionMode;
        }

        public SubstructuralDiscipline? Declared(ITypeParameter slot)
        {
            return OwnedTypes.DeclaredDiscipline((TypeParameter)slot);
        }

        public void RefuseDiscipline()
        {
            builder.Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidDisciplineProjection, declaration, null,
                new TextValue("the projected slot supplies the class discipline"));
        }

        public void Append(ITypeParameter slot, TypeParameterConstraintKind kind)
        {
            ((TypeParameter)slot).ConstraintsList.Add(new KeywordConstraint(kind));
        }

        public void Remove(ITypeParameter slot, int position)
        {
            ((TypeParameter)slot).ConstraintsList.RemoveAt(position);
        }

        public ITypeParameter CopiedSlot()
        {
            return CopyingMembers.CopiedSlot(Projected);
        }

        public void Share(ITypeParameter copied, ITypeParameterConstraint constraint)
        {
            ((TypeParameter)copied).ConstraintsList.Add((TypeParameterConstraint)constraint);
        }

        public void Settle(MemberModifiers written, SubstructuralDiscipline discipline, bool isOwned)
        {
            typeDef.Modifiers = written with { Discipline = discipline, IsOwned = isOwned };
        }

        public int OpenRegion(PackedSpecifierNode packed, bool wholeType)
        {
            typeDef.PackedRegions.Add(PackedRegionBuilder.Create(packed, wholeType));
            return typeDef.PackedRegions.Count - 1;
        }

        public void Pack(int region, MemberDeclarationNode member)
        {
            PackedRegionBuilder.Add(typeDef.PackedRegions[region], member, typeDef);
        }

        public void Field(FieldDeclarationNode node)
        {
            builder.ResolveField(node, typeDef);
        }

        public void Property(PropertyDeclarationNode node)
        {
            builder.PropertyBuilder.Resolve(node, typeDef);
        }

        public void Indexer(IndexerDeclarationNode node)
        {
            builder.IndexerBuilder.Resolve(node, typeDef);
        }

        public void Method(MethodDeclarationNode node)
        {
            builder.MethodBuilder.Resolve(node, typeDef);
        }

        public void RecordEntryPoint()
        {
            RecordEntryPointIfPresent(typeDef);
        }

        public void Constructor(ConstructorDeclarationNode node)
        {
            builder.constructorBuilder.Resolve(node, typeDef);
        }

        public void Operator(OperatorDeclarationNode node)
        {
            builder.OperatorBuilder.Resolve(node, typeDef);
        }

        public void CastOperator(CastOperatorDeclarationNode node)
        {
            builder.castOperatorBuilder.Resolve(node, typeDef);
        }

        public void RefuseTypeSlot(AssociatedTypeMemberMemberDeclarationNode member)
        {
            builder.Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.TypeSlotNotAllowedOnConcrete, member, null);
        }

        public void Unrecognized(MemberDeclarationNode member)
        {
            throw new InvalidOperationException($"Unrecognized member declaration node: {member.GetType().Name}");
        }

        public bool HasDefaultBlock()
        {
            return typeDef.DefaultBlock is not null;
        }

        public void RefuseDefaultBlock(DefaultBlockDeclarationNode block)
        {
            builder.Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateDefaultBlock, block, null, new NameValue(typeDef.Name));
        }

        public void Override(string name, ExpressionNode value)
        {
            (entries ??= []).Add(new DefaultValueEntry(name, new UnresolvedExpression(value)));
        }

        public void NestedOverride(string name, ExpressionNode value)
        {
            (nested ??= []).Add(new DefaultValueEntry(name, new UnresolvedExpression(value)));
        }

        public void Binding(string name, DefaultTypeBindingDefaultFieldInitializerNode node)
        {
            var overrides = nested ?? [];
            nested = null;
            var bound = builder.ScopeResolver.Resolve(node.TypeName, typeDef.Scope);
            (entries ??= []).Add(new DefaultBindingEntry(name, bound, overrides, node));
        }

        public void PublishDefaults(DefaultBlockDeclarationNode block)
        {
            typeDef.DefaultBlock = new DefaultBlock(entries ?? [], block);
        }
    }
}