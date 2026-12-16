using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

internal sealed class MethodBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;
    private readonly DelegateResolver delegateResolver;
    private readonly ConstraintResolver constraintResolver;

    public MethodBuilder(
        BuilderContext context,
        ScopeResolver scopeResolver,
        DelegateResolver delegateResolver,
        ConstraintResolver constraintResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
        this.delegateResolver = delegateResolver;
        this.constraintResolver = constraintResolver;
    }

    public void Resolve(MethodDeclarationNode methodDecl, IMethodHost host)
    {
        var name = methodDecl.Name.Lexeme;

        MemberNameValidation.Validate(name, host, methodDecl, context.Diagnostics);

        // The method's staticness lives on its scope: the single point at which a lookup leaving
        // the member for the declaring type loses access to instance members.
        var methodScope = new MethodScope(host.Scope);

        var method = new Method(name, ErrorType.Instance, [], default) { DeclarationNode = methodDecl };

        if(methodDecl.TypeParams is not null)
        {
            TypeParameterPopulator.Populate(
                method, methodScope, host as MistType, methodDecl.TypeParams, context.Diagnostics,
                context.Domains);
        }

        methodScope.IsStatic = methodDecl.Closing is null && !methodDecl.Modifiers.IsDefaultOrEmpty && methodDecl.Modifiers.Any(modifier => modifier is StaticModifierModifierNode);
        constraintResolver.ResolveGeneric(methodDecl.Constraints, method.TypeParametersList, methodScope);

        var common = delegateResolver.ResolveFullDelegate(methodDecl, methodScope, host, name);
        var closing = QualifiedMembers.Closing(methodDecl.Closing, host.Scope, scopeResolver);
        var modifiers = closing is null
            ? common.Modifiers
            : QualifiedMembers.Admit(methodDecl.Modifiers, common.Modifiers, name, methodDecl, context.Diagnostics);
        methodScope.IsStatic = modifiers.IsStatic;

        // `async` is a RETURN-TYPE TRANSFORM rather than a marker on the body: `async int` declares a
        // method producing Task<int>, and every caller sees that type. The body still returns the
        // int -- see BodyBinder.BindDelegate, which unwraps this again for the body's own target.
        var declaredReturn = scopeResolver.ResolveReturnTypeWithFailure(methodDecl.ReturnType, methodScope, common.Parameters);
        var returnType = modifiers.IsAsync
            ? scopeResolver.ConstructTask(declaredReturn.Type)
            : declaredReturn.Type
            ;
        var returnOwnership = MemberTypeBuilder.ResolveOwnership(methodDecl.ReturnOwnership);

        var resolvedMethod = new Method(name, returnType, common.Parameters, modifiers)
        {
            ImplementedClosing = closing,
            DeclaringType = host as MemberType,
            DeclaringBlock = host as ExtensionBlock,
            DeclarationNode = methodDecl,
            Body = common.Body,
            ReturnOwnership = returnOwnership,
            ReturnTypeIsFailed = declaredReturn.IsFailed,
            Scope = methodScope,
        };

        resolvedMethod.TypeParametersList.AddRange(method.TypeParametersList);
        foreach(var typeParameter in resolvedMethod.TypeParametersList)
        {
            typeParameter.DeclaringMethod = resolvedMethod;
        }

        constraintResolver.ResolveRefinements(methodDecl.Constraints, resolvedMethod.TypeParametersList, resolvedMethod.ParametersList);

        resolvedMethod.ContextBindingsList.AddRange(common.ContextBindings);
        resolvedMethod.DeclaredThisTier = common.DeclaredThisTier;

        context.Attributes.Build(methodDecl.Attributes, resolvedMethod.DeclaredAttributesList, host.Scope);
        host.MethodsList.Add(resolvedMethod);
    }
}