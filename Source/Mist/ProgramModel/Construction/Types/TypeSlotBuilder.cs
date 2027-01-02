using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

internal sealed class TypeSlotBuilder(BuilderContext context, ConstraintResolver constraintResolver)
{
    public void Resolve(AssociatedTypeSlotDeclarationNode slotDecl, AbstractType typeDef)
    {
        TypeSlotDeclaration.Resolve(slotDecl, new Site(context, constraintResolver, typeDef));
    }

    private sealed class Site(BuilderContext context, ConstraintResolver constraintResolver, AbstractType typeDef) : ITypeSlotDeclarationSite
    {
        public IReadOnlyList<ITypeSlot> Slots()
        {
            return typeDef.TypeSlotsList;
        }

        public string StripArity(string name)
        {
            return MistType.StripArity(name);
        }

        public string ArityName(string name, int arity)
        {
            return ScopeResolver.BuildArityName(name, arity);
        }

        public void RefuseModifiers(AssociatedTypeSlotDeclarationNode node)
        {
            context.Diagnostics.ReportAtNodeTyped(CommonDiagnostics.ModifiersOnAssociatedTypeSlot, node, null);
        }

        public void RefuseDuplicate(AssociatedTypeSlotDeclarationNode node, string name)
        {
            context.Diagnostics.ReportAtNodeTyped(CommonDiagnostics.DuplicateAssociatedTypeSlot, node, null, new NameValue(typeDef.Name), new NameValue(name));
        }

        public ITypeSlot Create(string name, int ordinal)
        {
            return new TypeSlot(name, ordinal, new MemberScope(typeDef.Scope), typeDef);
        }

        public void Populate(ITypeSlot slot, TypeParameterListNode? parameters)
        {
            var entity = (TypeSlot)slot;
            TypeParameterPopulator.Populate(entity, entity.Scope, entity, parameters, context.Diagnostics, context.Domains);
        }

        public void ResolveBound(ITypeSlot slot, ConstraintListNode bound)
        {
            var entity = (TypeSlot)slot;
            constraintResolver.ResolveConstraintList(bound, entity, entity.Scope);
        }

        public void ResolveWhere(ITypeSlot slot, ImmutableArray<WhereClauseNode> clauses)
        {
            var entity = (TypeSlot)slot;
            constraintResolver.Resolve(clauses, entity.TypeParametersList, entity.Scope);
        }

        public void Publish(ITypeSlot slot)
        {
            typeDef.TypeSlotsList.Add((TypeSlot)slot);
        }
    }
}