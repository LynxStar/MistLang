using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class BodyBinder
{
    /// <summary>
    /// Binds a method, constructor, operator or cast operator body.
    /// </summary>
    public static void BindDelegate(Method method, BuilderContext context)
    {
        BindDelegateBody(method, context).Install(method);
    }

    internal static BoundDelegate BindDelegateBody(Method method, BuilderContext context)
    {
        var body = new Block(method.Body!.Node);
        var bodyScope = new BodyScope(method.Scope);
        foreach(var parameter in method.ParametersList)
        {
            bodyScope.DeclareLocal(
                ParameterLocal(parameter), parameter.DeclarationNode ?? method.DeclarationNode ?? body.Node,
                context.Diagnostics, parameter.DeclarationNode?.Name.Span);
        }

        // A `with Type name` clause binds like a parameter and differs only in where the value comes
        // from: the caller passes a parameter, and the ambient context supplies this. Declared after
        // the parameters, so a clause reusing a parameter's name is the collision the scope reports
        // rather than a silent shadow.
        foreach(var binding in method.ContextBindingsList)
        {
            bodyScope.DeclareLocal(
                new LocalVariable(binding.Identifier, binding.ContextType) { IsContextBound = true, IsClauseBound = true },
                binding.Node ?? method.DeclarationNode ?? body.Node, context.Diagnostics,
                (binding.Node as ContextWithClauseWithClauseNode)?.Name.Span);
        }

        // A constructor chain's arguments are bound in the same scope as the body, since
        // they reference the constructor's parameters, and before it, matching the order
        // they run in.
        var chain = method is Constructor { ChainNode: { } node } constructor
            ? BindChainArguments(constructor, node, bodyScope, context)
            : null;

        // An async method's body returns the RESULT, not the task its signature advertises, so the
        // transform MethodBuilder applied is undone for the body's own target type.
        var isAsync = method.Modifiers.IsAsync;
        var returnType = method is Constructor ? context.Resolver.LookupWellKnown(WellKnownTypes.Void)
            : isAsync ? TaskResult.Of(method.ReturnType) ?? method.ReturnType
            : method.ReturnType
            ;

        BindStatements(
            body,
            new BindingContext(bodyScope, returnType)
            {
                IsAsyncContext = isAsync,
                ReturnTypeIsFailed = method.ReturnTypeIsFailed,
                EnclosingMethod = method,
                ExitCodeType = method.IsTopLevelProgram ? context.Resolver.LookupWellKnown(WellKnownTypes.Int32) : null,
                AssignedLocals = OperandFacts.AssignedNames(body.Node),
            },
            context);
        return new BoundDelegate(body, chain);
    }

    private static BoundChain BindChainArguments(Constructor constructor, ConstructorChainNode chain, BodyScope scope, BuilderContext context)
    {
        var argumentList = chain switch
        {
            ThisChainConstructorChainNode thisChain => thisChain.Arguments,
            BaseChainConstructorChainNode baseChain => baseChain.Arguments,
            _ => null,
        };

        var bindingCtx = new BindingContext(scope, returnType: null) { IsOutsideBody = true };

        var target = chain is BaseChainConstructorChainNode
            ? (constructor.DeclaringType as ConcreteType)?.BaseType
            : constructor.DeclaringType;

        if(target is null)
        {
            return new BoundChain(ArgumentBinder.Bind(argumentList, bindingCtx, context), null, null, null, []);
        }

        var ((arguments, writtenRef, _), choice) = ExpressionBinder.BindConstructorCall(target, argumentList, chain, bindingCtx, context);

        var interner = context.ProgramModel.TypeInterner;
        var parameterTypes = choice.Selected?.ParametersList.ConvertAll(parameter => choice.Substitution.Apply(parameter.Type, interner));

        var bound = choice.FailureExpression is { } failure
            ? [failure]
            : OwnedProvenance.AtParameters(
                context.ProgramModel.Clones,
                ImplicitConversions.AtParameters(arguments, choice.Form, interner, (scope, context)), choice.Selected?.ParametersList);
        var contextTypes = ContextBinding.TypesOf(choice.Selected, type => choice.Substitution.Apply(type, interner));
        return new BoundChain(bound, choice.Selected, parameterTypes, contextTypes, writtenRef);
    }

    /// <summary>
    /// Replaces the sentinel that Phase 2 parked with the resolved expression, returning null when
    /// there is no initializer so the caller can assign the result back unconditionally.
    /// <para>
    /// <see cref="InitializerScope"/> is where the no-receiver rule lives. The member's own type is
    /// pushed as target type because a declared type is the only target an initializer ever has; a
    /// member whose type the initializer itself decides passes none.
    /// </para>
    /// </summary>
    public static Expression? BindInitializer(
        Expression? parked, IMistType? memberType, Scope typeScope, BuilderContext context, bool memberTypeIsFailed = false)
    {
        // Matched rather than cast so that a future caller parking something other than an
        // ExpressionNode leaves the initializer unbound instead of throwing.
        if(parked?.Node is not ExpressionNode initializerNode)
        {
            return parked;
        }

        var scope = new BodyScope(typeScope as InitializerScope ?? new InitializerScope(typeScope));
        var bindingCtx = new BindingContext(scope, returnType: null) { IsOutsideBody = true };

        using(bindingCtx.PushTargetType(memberType, memberTypeIsFailed))
        {
            var interner = context.ProgramModel.TypeInterner;

            return ImplicitConversions.At(
                NewtypeLiterals.Admit(ExpressionBinder.BindExpression(initializerNode, bindingCtx, context), memberType, interner, (scope, context))!,
                memberType,
                interner, (scope, context));
        }
    }

    /// <summary>
    /// Accessors reach their enclosing type through a <see cref="MethodScope"/>, the same kind a
    /// method uses, because the one thing they need beyond a body is its narrowing of a static
    /// member's request away from an instance receiver.
    /// </summary>
    /// <param name="owningProperty">
    /// The property these accessors belong to, or null for an indexer's. What <c>field</c> resolves
    /// against, so passing null is also what refuses it: an indexer has no single slot behind it.
    /// </param>
    public static void BindAccessors(
        PropertyAccessor? getter,
        PropertyAccessor? setter,
        TypeResolution valueType,
        IReadOnlyList<Parameter> parameters,
        bool isStatic,
        Property? owningProperty,
        Scope typeScope,
        BuilderContext context)
    {
        var bound = BindAccessorBodies(getter, setter, valueType, parameters, isStatic, owningProperty, typeScope, context);
        bound.Getter?.Install(getter!);
        bound.Setter?.Install(setter!);
    }

    internal static (BoundAccessor? Getter, BoundAccessor? Setter) BindAccessorBodies(
        PropertyAccessor? getter, PropertyAccessor? setter, TypeResolution valueType, IReadOnlyList<Parameter> parameters,
        bool isStatic, Property? owningProperty, Scope typeScope, BuilderContext context)
    {
        return (
            BindAccessor(getter, valueType, parameters, isStatic, isSetter: false, owningProperty, typeScope, context),
            BindAccessor(setter, valueType, parameters, isStatic, isSetter: true, owningProperty, typeScope, context));
    }

    private static BoundAccessor? BindAccessor(
        PropertyAccessor? accessor,
        TypeResolution valueType,
        IReadOnlyList<Parameter> parameters,
        bool isStatic,
        bool isSetter,
        Property? owningProperty,
        Scope typeScope,
        BuilderContext context)
    {
        if(accessor is null || accessor.IsAuto)
        {
            return null;
        }

        var bodyScope = new BodyScope(new MethodScope(typeScope) { IsStatic = isStatic });
        var accessorNode = accessor.Body?.Node ?? accessor.ExpressionBody!.Node;

        foreach(var parameter in parameters)
        {
            bodyScope.DeclareLocal(
                ParameterLocal(parameter), parameter.DeclarationNode ?? accessorNode, context.Diagnostics,
                parameter.DeclarationNode?.Name.Span);
        }

        LocalVariable? value = null;
        if(isSetter)
        {
            value = new LocalVariable(ValueParameterName, valueType.Type) { TypeIsFailed = valueType.IsFailed };
            bodyScope.DeclareLocal(value, accessorNode, context.Diagnostics);
        }

        // A getter's `return` carries the value; a setter's body returns nothing, and its expression
        // body is a side effect whose type nothing constrains.
        if(accessor.Body is { } parked)
        {
            var body = new Block(parked.Node);
            BindBody(body, bodyScope, isSetter ? context.Resolver.LookupWellKnown(WellKnownTypes.Void) : valueType.Type,
                context, owningProperty, returnTypeIsFailed: !isSetter && valueType.IsFailed);
            return new BoundAccessor(body, null, value);
        }

        var expression = BindAccessorExpression(
            accessor.ExpressionBody, isSetter ? null : valueType, bodyScope, owningProperty, context);
        return new BoundAccessor(null, expression, value);
    }

    private const string ValueParameterName = "value";

    private static Expression? BindAccessorExpression(
        Expression? parked, TypeResolution? target, BodyScope scope, Property? owningProperty, BuilderContext context)
    {
        if(parked?.Node is not ExpressionNode expressionNode)
        {
            return parked;
        }

        var bindingCtx = new BindingContext(scope, returnType: null) { EnclosingProperty = owningProperty };

        if(target is not { } targetType)
        {
            return ExpressionBinder.BindExpression(expressionNode, bindingCtx, context);
        }

        using(bindingCtx.PushTargetType(targetType.Type, targetType.IsFailed))
        {
            var interner = context.ProgramModel.TypeInterner;

            return ImplicitConversions.At(
                NewtypeLiterals.Admit(ExpressionBinder.BindExpression(expressionNode, bindingCtx, context), targetType.Type, interner, (scope, context))!,
                targetType.Type,
                interner, (scope, context));
        }
    }

    public static void BindBody(
        Block body, BodyScope scope, IMistType? returnType, BuilderContext context,
        Property? enclosingProperty = null, bool returnTypeIsFailed = false)
    {
        BindStatements(body, new BindingContext(scope, returnType)
        {
            EnclosingProperty = enclosingProperty,
            ReturnTypeIsFailed = returnTypeIsFailed,
            AssignedLocals = OperandFacts.AssignedNames(body.Node),
        }, context);
    }

    /// <summary>
    /// Binds a block nested inside a body, under a scope of its own but everything else inherited.
    /// </summary>
    /// <param name="returnType">
    /// What a <c>return</c> in this block answers to where that differs from the enclosing member's,
    /// as in a lambda body. Null inherits the enclosing one.
    /// </param>
    public static void BindNestedBlock(
        Block block,
        BodyScope scope,
        BindingContext enclosing,
        BuilderContext context,
        IMistType? returnType = null)
    {
        BindStatements(
            block,
            new BindingContext(scope, returnType, enclosing),
            context);
    }

    /// <summary>
    /// A synthetic block over statements that were written in an ENCLOSING one, for the tail a
    /// <c>with</c> declaration scopes. It borrows the enclosing block's AST node, having no node of
    /// its own -- the braces it stands for were never written.
    /// </summary>
    internal static Block BindStatementList(
        BlockNode enclosingNode,
        IReadOnlyList<StatementNode> nodes,
        BodyScope scope,
        BindingContext enclosing,
        BuilderContext context)
    {
        return new Block(enclosingNode)
        {
            Statements = BindList(
                enclosingNode, nodes, new BindingContext(scope, enclosing.ReturnType, enclosing), context),
        };
    }

    private static void BindStatements(Block block, BindingContext bindingCtx, BuilderContext context)
    {
        block.Statements = BindList(block.Node, block.Node.Statements, bindingCtx, context);
    }

    /// <summary>
    /// A <c>with</c> DECLARATION scopes its name over the rest of the list, so the tail becomes its body
    /// and the walk stops -- consumed here rather than in StatementBinder because no other statement's
    /// meaning depends on what follows it, and only the list knows what does. The tail is bound through
    /// this method too, since it may declare a <c>with</c> of its own.
    /// </summary>
    private static List<Statement> BindList(
        BlockNode enclosingNode,
        IReadOnlyList<StatementNode> nodes,
        BindingContext bindingCtx,
        BuilderContext context)
    {
        var statements = new List<Statement>(nodes.Count);
        LocalFunctionBinder.Declare(nodes, bindingCtx, context);

        for(var i = 0; i < nodes.Count; i++)
        {
            if(StatementBinder.BindWithDeclaration(
                enclosingNode, nodes[i], [.. nodes.Skip(i + 1)], bindingCtx, context) is { } scoped)
            {
                statements.Add(scoped);
                break;
            }

            statements.Add(StatementBinder.BindStatement(nodes[i], bindingCtx, context));
            (bindingCtx.Scope as BodyScope)?.Settle();
        }

        return statements;
    }

    internal static LocalVariable ParameterLocal(Parameter parameter)
    {
        return new LocalVariable(parameter.Name, parameter.Type)
        {
            Ownership = parameter.Modifier.Ownership,
            IsRef = parameter.Modifier.IsRef,
            Parameter = parameter,
            TypeIsFailed = parameter.IsFailed,
        };
    }
}