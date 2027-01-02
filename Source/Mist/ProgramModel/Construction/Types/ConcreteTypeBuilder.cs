using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// Phase 2 builder for classes and structs.
/// </summary>
internal sealed partial class ConcreteTypeBuilder : MemberTypeBuilder
{
    private readonly ConstructorBuilder constructorBuilder;
    private readonly CastOperatorBuilder castOperatorBuilder;

    public ConcreteTypeBuilder(BuilderContext context, ScopeResolver scopeResolver)
        : base(context, scopeResolver)
    {
        constructorBuilder = new ConstructorBuilder(context, DelegateResolver, ConstraintResolver);
        castOperatorBuilder = new CastOperatorBuilder(context, scopeResolver, DelegateResolver);
    }

    public void Build(ConcreteType typeDef)
    {
        SetModifiers(typeDef);
        BuildWithModifiers(typeDef);
    }

    internal void BuildWithModifiers(ConcreteType typeDef)
    {
        var body = (BodyTypeTypeDeclarationNode)typeDef.DeclarationNode!;
        ConcreteDeclaration.Build(body.TypeBody, new Site(this, typeDef, body));
    }

    internal void SetModifiers(ConcreteType typeDef)
    {
        var body = (BodyTypeTypeDeclarationNode)typeDef.DeclarationNode!;
        var modifiers = ModifierBuilder.Build(body.TypeBody, Context.Diagnostics, typeDef.DeclaringType);

        if(typeDef.NewtypeDeclaration is { } newtypeDeclaration)
        {
            var written = ModifierBuilder.Build(newtypeDeclaration, Context.Diagnostics, typeDef.DeclaringType);
            var plan = new NewtypeModifiers(modifiers, written, NewtypeCloner.DeclaresReadonly(typeDef));
            modifiers = modifiers with { Accessibility = plan.Access, IsReadonly = plan.IsReadonly };
        }

        typeDef.Modifiers = modifiers;
    }

    internal static void BindCloneDiscipline(ClassType clone, IMistType argument)
    {
        var element = OwnedTypes.Unwrapped(argument);
        clone.ClonedDisciplineSlot = (TypeParameter?)ConcreteDeclaration.CloneSlot(element, OwnedTypes.ProjectionOrigin(element), clone.TypeParametersList);
        clone.Modifiers = clone.Modifiers with { Discipline = OwnedTypes.DisciplineOf(element) };
    }

    private void ResolveField(FieldDeclarationNode fieldDecl, ConcreteType typeDef)
    {
        var name = fieldDecl.Name.Lexeme;
        var scope = new MemberScope(typeDef.Scope);
        var resolution = ScopeResolver.ResolveWithFailure(fieldDecl.Type, scope);
        var type = SpreadMember.AggregateType(resolution.Type, ScopeResolver.Interner);
        var modifiers = ModifierBuilder.ForMember(fieldDecl, Context.Diagnostics, typeDef);
        var plan = new FieldPlan(fieldDecl, modifiers);

        MemberNameValidation.Validate(name, typeDef.Name, fieldDecl, Context.Diagnostics);
        StorageTypeValidation.Validate(type, $"Field '{typeDef.Name}.{name}'", fieldDecl, Context);

        if(plan.RefuseAsync)
        {
            Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AsyncOnlyOnMethods, fieldDecl, null);
        }

        if(plan.ValidateIntrinsic)
        {
            // Backend-provided storage, so only meaningful when public: nothing outside the type
            // could otherwise observe it.
            IntrinsicMemberValidation.Validate(typeDef.IsIntrinsic, typeDef.Name, plan.IsPublic, fieldDecl, Context.Diagnostics);
        }

        var field = new Field(name, type, plan.Ownership, modifiers)
        {
            TypeIsFailed = resolution.IsFailed,
            DeclaringType = typeDef,
            DeclarationNode = fieldDecl,
            Scope = scope,
            Initializer = plan.Initializer is { } written ? new UnresolvedExpression(written) : null,
        };
        Context.Attributes.Build(fieldDecl.Attributes, field.DeclaredAttributesList, typeDef.Scope);
        typeDef.FieldsList.Add(field);
    }
}