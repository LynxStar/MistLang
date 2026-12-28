using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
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

    internal static TaskCombiner Combiner(IMethodHost host, string name, MemberModifiers modifiers, IReadOnlyList<Parameter> parameters, IMistType result)
    {
        if(host is not ClassType { Assembly.Kind: MistAssemblyKind.Standard, TypeParametersList: [var element] } owner
            || owner.FullyQualifiedName != WellKnownTypes.TaskGeneric.FullyQualifiedName
            || modifiers is not { IsStatic: true, IsIntrinsic: true, IsRef: false }
            || parameters is not [{ Modifier.IsRef: false } input]
            || Indexability.ArrayElement(input.Type) is not ConstructedType { Definition: var source, TypeArguments: [var item] }
            || !ReferenceEquals(source, owner) || !ReferenceEquals(item, element)
            || result is not ConstructedType { Definition: var target, TypeArguments: [var output] } || !ReferenceEquals(target, owner))
        {
            return TaskCombiner.None;
        }

        return name switch
        {
            "WhenAll" when ReferenceEquals(Indexability.ArrayElement(output), element) => TaskCombiner.All,
            "WhenAny" when ReferenceEquals(output, element) => TaskCombiner.Any,
            _ => TaskCombiner.None,
        };
    }

    internal static TypeParameter? FactorySlot(IMethodHost host, IMistType result)
    {
        return host is ClassType { DisciplineSlot: { } slot } holder
            && result is ConstructedType { Definition: ClassType definition }
            && ReferenceEquals(holder.ProjectionSource ?? holder, definition.ProjectionSource ?? definition)
            && ReferenceEquals(ClassType.DisciplineArgument(result), slot) && OwnedDeclarations.IsOwned(result)
            ? slot : null;
    }

    internal static int? FactoryLender(TypeParameter slot, List<Parameter> parameters)
    {
        if(slot.ProjectedOwnership is not (OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef))
        {
            return null;
        }

        var input = parameters.FindIndex(parameter => ReferenceEquals(parameter.Type, slot));
        return input >= 0 && input == parameters.FindLastIndex(parameter => ReferenceEquals(parameter.Type, slot))
            && parameters[input].Modifier == ParameterModifier.ForQualification(slot.ProjectedOwnership.Value)
            ? input : null;
    }

    public void Resolve(MethodDeclarationNode methodDecl, IMethodHost host)
    {
        var name = methodDecl.Name.Lexeme;
        var access = CopyingMembers.Access(host, methodDecl, scopeResolver);
        if(access == CopyAccess.Never)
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

        methodScope.IsStatic = methodDecl.Closing is null && !methodDecl.Modifiers.IsDefaultOrEmpty && methodDecl.Modifiers.Any(modifier => modifier is StaticModifierModifierNode);
        var constraints = methodDecl.Constraints;
        var conditions = new List<TypeParameter>();
        if(access == CopyAccess.WhereCopied && host is ClassType copying)
        {
            var copied = CopyingMembers.CopiedSlot(copying);
            methodScope.DeclareType(copied.Name, copied);
            methodScope.Conditions.Add(copied);
            conditions.Add(copied);
        }

        if(!constraints.IsDefaultOrEmpty && host is ClassType { DisciplineSlot: { } projected }
            && !method.TypeParametersList.Exists(parameter => parameter.Name == projected.Name))
        {
            foreach(var clause in constraints.OfType<GenericConstraintClauseWhereClauseNode>().Where(clause => clause.Name.Lexeme == projected.Name))
            {
                if(clause.Constraints.Constraint is OwnedConstraintConstraintNode && clause.Constraints.Constraints.IsDefaultOrEmpty)
                {
                    if(projected.ProjectedOwnership != OwnershipKind.Owned)
                    {
                        return;
                    }

                    var proven = new TypeParameter(projected.Name, projected.Ordinal, methodScope, host as MistType)
                    {
                        EnclosingParameter = projected,
                        ProjectedOwnership = OwnershipKind.Owned,
                    };
                    constraintResolver.Resolve([clause], [proven], methodScope);
                    conditions.Add(proven);
                    constraints = constraints.Remove(clause);
                }
            }
        }

        if(!constraints.IsDefaultOrEmpty && host is MemberType container)
        {
            foreach(var group in constraints.OfType<GenericConstraintClauseWhereClauseNode>().GroupBy(clause => clause.Name.Lexeme))
            {
                if(container.TypeParametersList.Find(parameter => parameter.Name == group.Key) is not { } enclosing
                    || method.TypeParametersList.Exists(parameter => parameter.Name == group.Key))
                {
                    continue;
                }

                var assumption = new TypeParameter(enclosing.Name, enclosing.Ordinal, methodScope, container)
                {
                    EnclosingParameter = enclosing,
                    ProjectedOwnership = enclosing.ProjectedOwnership,
                };
                assumption.ConstraintsList.AddRange(enclosing.ConstraintsList);
                methodScope.DeclareType(group.Key, assumption);
                constraintResolver.Resolve([.. group], [assumption], methodScope);
                conditions.Add(assumption);
                methodScope.Conditions.Add(assumption);
                constraints = constraints.RemoveRange(group);
            }
        }

        constraintResolver.ResolveGeneric(constraints, method.TypeParametersList, methodScope);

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
        int? projectedLoan = null;
        var returnOwnership = MemberTypeBuilder.ResolveOwnership(methodDecl.ReturnOwnership);

        if(methodDecl.Loan is not null && methodDecl.ReturnOwnership is null)
        {
            var source = common.Parameters.Find(parameter => parameter.Name == methodDecl.Loan.Source.Lexeme);
            returnOwnership = source is not null && (TypeIdentity.Same(returnType, source.Type) || BorrowedElements.IsRelocation(host as MemberType, name, modifiers)) ? OwnershipKind.Borrowed : OwnershipKind.Owned;
        }
        else if(methodDecl.ReturnOwnership is null && modifiers.IsStatic && FactorySlot(host, returnType) is { } slot)
        {
            returnOwnership = OwnershipKind.Owned;
            projectedLoan = FactoryLender(slot, common.Parameters);
        }
        else if(methodDecl.ReturnOwnership is null && (OptionalUnion.InnerType(declaredReturn.Type) ?? declaredReturn.Type) is TypeParameter { ProjectedOwnership: OwnershipKind.Owned })
        {
            returnOwnership = OwnershipKind.Owned;
        }

        var resolvedMethod = new Method(name, returnType, common.Parameters, modifiers)
        {
            TaskCombiner = method.TypeParametersList.Count == 0 ? Combiner(host, name, modifiers, common.Parameters, returnType) : TaskCombiner.None,
            ImplementedClosing = closing,
            DeclaringType = host as MemberType,
            DeclaringBlock = host as ExtensionBlock,
            DeclarationNode = methodDecl,
            Body = common.Body,
            ReturnOwnership = returnOwnership,
            ReturnedLoanParameter = projectedLoan,
            ReturnTypeIsFailed = declaredReturn.IsFailed,
            Scope = methodScope,
        };

        if(methodDecl.Loan is { } loan)
        {
            var source = resolvedMethod.ParametersList.FindIndex(parameter => parameter.Name == loan.Source.Lexeme);
            if(source == 0 && BorrowedElements.IsRelocation(resolvedMethod))
            {
                resolvedMethod.ReturnedLoanParameter = source;
            }
            else if(source >= 0 && resolvedMethod.ParametersList[source].Modifier is { IsRef: false, Ownership: OwnershipKind.Borrowed }
                && !common.Modifiers.IsAsync && common.Body is not null
                && (returnOwnership == OwnershipKind.Owned || (returnOwnership == OwnershipKind.Borrowed && TypeIdentity.Same(returnType, resolvedMethod.ParametersList[source].Type)))
                && (OwnedDeclarations.IsOwned(returnType) || returnType is ConstructedType { Definition: ClassType { ProjectionSource: not null, ProjectionMode: OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef } }))
            {
                resolvedMethod.ReturnedLoanParameter = source;
            }
            else
            {
                context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.InvalidReceiverCapture, loan, null, new NameValue(loan.Source.Lexeme));
            }
        }

        resolvedMethod.EnclosingConditions.AddRange(conditions);
        resolvedMethod.TypeParametersList.AddRange(method.TypeParametersList);
        foreach(var typeParameter in resolvedMethod.TypeParametersList)
        {
            typeParameter.DeclaringMethod = resolvedMethod;
        }

        constraintResolver.ResolveRefinements(constraints, resolvedMethod.TypeParametersList, resolvedMethod.ParametersList, allowsStorage: host is ConcreteType);

        resolvedMethod.ContextBindingsList.AddRange(common.ContextBindings);
        resolvedMethod.DeclaredThisTier = common.DeclaredThisTier;

        context.Attributes.Build(methodDecl.Attributes, resolvedMethod.DeclaredAttributesList, host.Scope);
        host.MethodsList.Add(resolvedMethod);
        if(resolvedMethod.TypeParametersList.Count > 0 || host is MemberType { TypeParametersList.Count: > 0 })
        {
            var signature = OverloadSignature.Of(resolvedMethod, TypeSubstitution.Empty, null);
            var family = host.MethodsList.Where(candidate => candidate.Name == name && OverloadSignature.Of(candidate, TypeSubstitution.Empty, null) == signature).ToList();
            if(family.Count > 1 && family.Any(other => !OverloadSignature.Conditions(other).SequenceEqual(OverloadSignature.Conditions(resolvedMethod))))
            {
                for(var i = 0; i < family.Count; i++)
                {
                    family[i].ConstraintOverloadName = $"{name}ʹ{i}";
                }
            }
        }
    }
}