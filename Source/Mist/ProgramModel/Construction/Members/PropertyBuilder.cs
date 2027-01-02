using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class PropertyBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly AccessorBuilder accessorBuilder;

    public PropertyBuilder(BuilderContext context, ScopeResolver scopeResolver, AccessorBuilder accessorBuilder)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        this.accessorBuilder = accessorBuilder;
    }

    public void Resolve(PropertyDeclarationNode propertyDecl, IMethodHost host)
    {
        switch(PropertyPlan.Form(propertyDecl))
        {
            case PropertyForm.Block:
                var block = (BlockPropertyPropertyDeclarationNode)propertyDecl;
                Resolve(block, host, block.Name.Lexeme, block.Type, block.Closing, block.Attributes);
                break;
            case PropertyForm.Expression:
                var expr = (ExpressionBodiedPropertyPropertyDeclarationNode)propertyDecl;
                Resolve(expr, host, expr.Name.Lexeme, expr.Type, expr.Closing, expr.Attributes);
                break;
        }
    }

    private void Resolve<TNode>(TNode node, IMethodHost host, string name, TypeReferenceNode declaredType,
        ClosingQualifierNode? qualifier, ImmutableArray<AttributeListNode> attributes)
        where TNode : PropertyDeclarationNode, IHasModifiersNode
    {
        var scope = new MemberScope(host.Scope);
        var resolution = scopeResolver.ResolveWithFailure(declaredType, scope);
        var type = resolution.Type;
        var closing = QualifiedMembers.Closing(qualifier, host.Scope, scopeResolver);
        var modifiers = ModifierBuilder.ForMember(node, context.Diagnostics, host);
        if(closing is not null)
        {
            modifiers = QualifiedMembers.Admit(node.Modifiers, modifiers, name, node, context.Diagnostics);
        }

        var block = node as BlockPropertyPropertyDeclarationNode;
        var admitsBody = block is not null && PropertyPlan.AdmitsBody(block, IntrinsicMemberValidation.AdmitsBody(host));
        var plan = new PropertyPlan(modifiers, host.IsIntrinsic, admitsBody);
        MemberNameValidation.Validate(name, host, node, context.Diagnostics);
        StorageTypeValidation.Validate(type, $"Property '{host.Name}.{name}'", node, context);

        if(plan.RefuseAsync)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, node, null);
        }

        if(plan.ValidateIntrinsic)
        {
            IntrinsicMemberValidation.Validate(plan.ValidContainer, host.Name, modifiers.Accessibility == Accessibility.Public, node, context.Diagnostics);
        }

        PropertyAccessor? getter;
        PropertyAccessor? setter = null;
        if(block is not null)
        {
            var site = new AccessorSite(name, modifiers, host as MemberType, host.IsAbstract, host is ExtensionBlock, closing is not null);
            (getter, setter) = BuildAccessors(block, site, plan);
        }
        else
        {
            if(plan.RefuseBody)
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, node, null, new NameValue(name));
            }

            PropertyDeclarationNode declaration = node;
            var expr = (ExpressionBodiedPropertyPropertyDeclarationNode)declaration;
            getter = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(expr.Body) };
        }

        var property = new Property(name, SpreadMember.AggregateType(type, scopeResolver.Interner), modifiers)
        {
            Scope = scope,
            DeclaringType = host as MemberType,
            DeclaringBlock = host as ExtensionBlock,
            DeclarationNode = node,
            TypeIsFailed = resolution.IsFailed,
            ImplementedClosing = closing,
            Getter = getter,
            Setter = setter,
            Initializer = block is not null && PropertyPlan.Initializer(block, host.IsAbstract) is { } init ? new UnresolvedExpression(init) : null,
        };

        if(PropertyPlan.Empty(getter is not null, setter is not null))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.EmptyAccessorList, node, null, new NameValue(name));
        }

        context.Attributes.Build(attributes, property.DeclaredAttributesList, host.Scope);
        host.PropertiesList.Add(property);
    }

    private (PropertyAccessor? Getter, PropertyAccessor? Setter) BuildAccessors(BlockPropertyPropertyDeclarationNode block, AccessorSite site, PropertyPlan plan)
    {
        PropertyAccessor? getter = null;
        PropertyAccessor? setter = null;
        foreach(var node in block.Accessors)
        {
            var shape = AccessorShape.Read(node);
            if(PropertyPlan.RefuseExtensionAuto(site.IsExtension, shape.IsAuto))
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ExtensionPropertyCannotHaveAutoAccessor, node, null, new NameValue(site.MemberName));
            }

            if(plan.RefuseAccessorBody(shape.IsAuto))
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberCannotHaveBody, node, null, new NameValue(site.MemberName));
            }

            switch(shape.Slot)
            {
                case AccessorSlot.Getter:
                    getter = accessorBuilder.BuildGetter(shape.Promise, shape.Modifier, site, node, shape.IsAuto, shape.Body, shape.Expression);
                    break;
                case AccessorSlot.Setter:
                    setter = accessorBuilder.BuildSetter(shape.Promise, shape.Modifier, site, node, shape.IsAuto, false, shape.Body, shape.Expression);
                    break;
                case AccessorSlot.Init:
                    setter = accessorBuilder.BuildInitAccessor(shape.Promise, shape.Modifier, site, node, shape.IsAuto, shape.Body, shape.Expression);
                    break;
            }
        }

        return (getter, setter);
    }
}