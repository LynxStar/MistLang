using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
        var access = CopyingMembers.Access(host, methodDecl, scopeResolver);
        if(MethodShape.IsOmitted(access))
        {
            return;
        }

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

        methodScope.IsStatic = MethodShape.IsStatic(methodDecl);
        var owner = host as MemberType;
        var conditions = MethodConditions.Select(access, methodDecl.Constraints, owner, method.TypeParametersList,
            MethodReturnFacts.Instance, new ConditionSite(constraintResolver, methodScope, owner));
        if(conditions.IsOmitted)
        {
            return;
        }

        constraintResolver.ResolveGeneric(conditions.Remaining, method.TypeParametersList, methodScope);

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
        var returnType = MethodShape.ReturnsTask(modifiers)
            ? scopeResolver.ConstructTask(declaredReturn.Type)
            : declaredReturn.Type
            ;
        var returned = MethodReturns.Plan(methodDecl, MemberTypeBuilder.ResolveOwnership(methodDecl.ReturnOwnership), owner, modifiers,
            declaredReturn.Type, returnType, common.Parameters, common.Body is not null, MethodReturnFacts.Instance);

        var resolvedMethod = new Method(name, returnType, common.Parameters, modifiers)
        {
            TaskCombiner = TaskCombiners.Classify(owner, name, modifiers, method.TypeParametersList.Count, common.Parameters, returnType, MethodReturnFacts.Instance),
            ImplementedClosing = closing,
            DeclaringType = owner,
            DeclaringBlock = host as ExtensionBlock,
            DeclarationNode = methodDecl,
            Body = common.Body,
            ReturnOwnership = returned.Ownership,
            ReturnedLoanParameter = returned.Lender,
            ReturnTypeIsFailed = declaredReturn.IsFailed,
            Scope = methodScope,
        };

        if(returned.RefusesLoan)
        {
            var loan = methodDecl.Loan!;
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidReceiverCapture, loan, null, new NameValue(loan.Source.Lexeme));
        }

        resolvedMethod.EnclosingConditions.AddRange(conditions.Conditions.Cast<TypeParameter>());
        resolvedMethod.TypeParametersList.AddRange(method.TypeParametersList);
        foreach(var typeParameter in resolvedMethod.TypeParametersList)
        {
            typeParameter.DeclaringMethod = resolvedMethod;
        }

        constraintResolver.ResolveRefinements(conditions.Remaining, resolvedMethod.TypeParametersList, resolvedMethod.ParametersList, allowsStorage: host is ConcreteType);

        resolvedMethod.ContextBindingsList.AddRange(common.ContextBindings);
        resolvedMethod.DeclaredThisTier = common.DeclaredThisTier;

        context.Attributes.Build(methodDecl.Attributes, resolvedMethod.DeclaredAttributesList, host.Scope);
        host.MethodsList.Add(resolvedMethod);
        OverloadNames.Assign(resolvedMethod, host.MethodsList, owner, NameSite.Instance);
    }

    private sealed class ConditionSite(ConstraintResolver resolver, MethodScope scope, MemberType? owner) : IMethodConditionSite
    {
        public ITypeParameter CopiedSlot(IMemberType holder)
        {
            return CopyingMembers.CopiedSlot((ClassType)holder);
        }

        public ITypeParameter Condition(ITypeParameter enclosing, OwnershipKind? mode, bool keepsBounds)
        {
            var source = (TypeParameter)enclosing;
            var condition = new TypeParameter(source.Name, source.Ordinal, scope, owner)
            {
                EnclosingParameter = source,
                ProjectedOwnership = mode,
            };
            if(keepsBounds)
            {
                condition.ConstraintsList.AddRange(source.ConstraintsList);
            }

            return condition;
        }

        public void Declare(ITypeParameter condition)
        {
            scope.DeclareType(condition.Name, (TypeParameter)condition);
        }

        public void Resolve(IReadOnlyList<GenericConstraintClauseWhereClauseNode> clauses, ITypeParameter condition)
        {
            resolver.Resolve([.. clauses], [(TypeParameter)condition], scope);
        }

        public void Assume(ITypeParameter condition)
        {
            scope.Conditions.Add((TypeParameter)condition);
        }
    }

    private sealed class NameSite : IOverloadNameSite
    {
        public static NameSite Instance { get; } = new();

        public string? Signature(IMethod method)
        {
            return OverloadSignature.Of((Method)method, TypeSubstitution.Empty, null);
        }

        public IReadOnlyList<string> Conditions(IMethod method)
        {
            return [.. OverloadSignature.Conditions((Method)method)];
        }

        public void Name(IMethod method, string spelling)
        {
            ((Method)method).ConstraintOverloadName = spelling;
        }
    }
}