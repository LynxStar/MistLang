using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The target type says what the parameters are and what the result should be, and inference supplies
/// whatever it does not -- so a lambda in a typed slot need not restate the slot, and one in an untyped
/// slot must state enough to stand on its own.
/// </summary>
internal static class LambdaBinder
{
    private readonly record struct DeclaredParameter(string Name, TypeReferenceNode? Type, SyntaxNode Node, SourceSpan? NameSpan);

    internal static Expression Bind(LambdaExpressionNode node, BindingContext ctx, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var target = ContextualLambdaTarget.Of(ctx.TargetType, interner);

        if(target is not null && target.ParameterTypes.Count != DeclaredParameterCount(node))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LambdaArityMismatch, node, null, DiagnosticSnapshot.Type(target, target.Name), new QuantityValue(target.ParameterTypes.Count), new QuantityValue(DeclaredParameterCount(node)));

            return new ErrorExpression(node);
        }

        var unionArm = ContextualLambdaTarget.GeneralUnionArmOf(ctx.TargetType, interner);
        var isGeneralUnion = ContextualLambdaTarget.IsGeneralUnion(ctx.TargetType, interner);
        var signatureIsFailed = ctx.TargetTypeIsFailed
            && (target is not null || ContextualLambdaTarget.HasUnresolvedArm(ctx.TargetType));
        return Bind(node, target?.ParameterTypes, target?.ReturnType, target?.IsPure ?? false, unionArm, isGeneralUnion,
            signatureIsFailed, ctx, context);
    }

    internal static Expression BindWithParameters(
        LambdaExpressionNode node, IReadOnlyList<IMistType> parameterTypes, BindingContext ctx, BuilderContext context)
    {
        return parameterTypes.Count == DeclaredParameterCount(node)
            ? Bind(node, parameterTypes, returnType: null, targetIsPure: false, unionArm: null, isGeneralUnion: false,
                signatureIsFailed: false, ctx, context)
            : new ErrorExpression(node);
    }

    internal static int DeclaredParameterCount(LambdaExpressionNode node)
    {
        return ParameterNodes(Parts(node).Params).Count;
    }

    internal static bool NeedsParameterTypes(LambdaExpressionNode node)
    {
        return ParameterNodes(Parts(node).Params).Exists(parameter => parameter.Type is null);
    }

    internal static List<IMistType?> StatedParameterTypes(
        LambdaExpressionNode node, BindingContext ctx, BuilderContext context)
    {
        return ParameterNodes(Parts(node).Params)
            .ConvertAll(parameter => parameter.Type is { } typeRef ? context.Resolver.Resolve(typeRef, ctx.Scope) : null);
    }

    private static Expression Bind(
        LambdaExpressionNode node,
        IReadOnlyList<IMistType>? parameterTypes,
        IMistType? returnType,
        bool targetIsPure,
        IMistType? unionArm,
        bool isGeneralUnion,
        bool signatureIsFailed,
        BindingContext ctx,
        BuilderContext context)
    {
        var (modifiers, parameterList, expressionBody, blockBody) = Parts(node);

        var isAsync = modifiers.Any(modifier => modifier is AsyncLambdaModifierLambdaModifierNode);
        var isStatic = modifiers.Any(modifier => modifier is StaticLambdaModifierLambdaModifierNode);
        var promises = new LambdaPromises(
            modifiers.Any(modifier => modifier is PureLambdaModifierLambdaModifierNode),
            modifiers.Any(modifier => modifier is LocalLambdaModifierLambdaModifierNode),
            targetIsPure);
        var declared = ParameterNodes(parameterList);

        if(promises.IsLocal && (promises.IsPure || promises.TargetIsPure))
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PureAndLocal, node, null);
        }

        var enclosing = ctx.Scope;
        var scope = new BodyScope(enclosing);
        ctx.Scope = scope;

        try
        {
            if(DeclareParameters(declared, parameterTypes, signatureIsFailed, scope, ctx, context) is not { } parameters)
            {
                return new ErrorExpression(node);
            }

            // An async lambda's body is an async context and produces the RESULT, exactly as an async
            // method's does; the delegate it fills still says the task. Both are restored after,
            // because the lambda sits inside a body whose own context is unaffected by it.
            var enclosingIsAsync = ctx.IsAsyncContext;
            var enclosingInLambda = ctx.InLambda;
            ctx.IsAsyncContext = isAsync || enclosingIsAsync;
            ctx.InLambda = true;

            TypeResolution? bodyTarget = null;
            if(returnType is not null)
            {
                var result = isAsync ? TaskResult.Of(returnType) ?? returnType : returnType;
                bodyTarget = new TypeResolution(result, PriorFailure.InTypeSlot(result, signatureIsFailed));
            }
            else if(signatureIsFailed)
            {
                bodyTarget = new TypeResolution(ErrorType.Instance, IsFailed: true);
            }

            try
            {
                return expressionBody is not null
                    ? BindExpressionBodied(
                        node, expressionBody, parameters, isStatic, isAsync, promises, returnType, bodyTarget, unionArm, isGeneralUnion, ctx, context)
                    : BindBlockBodied(
                        node, blockBody!, parameters, isStatic, isAsync, promises, returnType, bodyTarget, unionArm, isGeneralUnion, ctx, context)
                    ;
            }
            finally
            {
                ctx.IsAsyncContext = enclosingIsAsync;
                ctx.InLambda = enclosingInLambda;
            }
        }
        finally
        {
            ctx.Scope = enclosing;
        }
    }

    private static Expression BindExpressionBodied(
        LambdaExpressionNode node,
        ExpressionNode body,
        List<LocalVariable> parameters,
        bool isStatic,
        bool isAsync,
        LambdaPromises promises,
        IMistType? returnType,
        TypeResolution? bodyTarget,
        IMistType? unionArm,
        bool isGeneralUnion,
        BindingContext ctx,
        BuilderContext context)
    {
        Expression result;
        var enclosingReturn = ctx.ReturnType;
        var enclosingReturnFailed = ctx.ReturnTypeIsFailed;
        ctx.ReturnType = bodyTarget?.Type;
        ctx.ReturnTypeIsFailed = bodyTarget?.IsFailed == true;
        try
        {
            using(ctx.PushTargetType(ctx.ReturnType, ctx.ReturnTypeIsFailed))
            {
                var value = ExpressionBinder.BindExpression(body, ctx, context);
                value = ctx.LambdaReadings.TypingOf(node) is { } read ? PositionArguments.Typed(value, read, ctx, context) : value;
                result = ImplicitConversions.At(value, bodyTarget?.Type, context.ProgramModel.TypeInterner, (ctx.Scope, context));
            }
        }
        finally
        {
            ctx.ReturnType = enclosingReturn;
            ctx.ReturnTypeIsFailed = enclosingReturnFailed;
        }

        var produced = CaptureScope.Leaving(result.Type, result, context.ProgramModel.TypeInterner);
        var declared = returnType
            ?? (isAsync ? context.Resolver.ConstructTask(produced) : produced);

        if(returnType is null && bodyTarget?.IsFailed != true && HasUnboundPropagation(result))
        {
            return BindExpressionBodied(node, body, parameters, isStatic, isAsync, promises, declared, new TypeResolution(produced), unionArm, isGeneralUnion, ctx, context);
        }

        var functionType = FunctionTypeOf(parameters, declared, promises, context);
        return new LambdaExpression(
            node, parameters, result, body: null, isStatic, functionType)
        {
            IsAsync = isAsync,
            IsPure = promises.IsPure,
            IsLocal = promises.IsLocal,
            IsTargetTyped = returnType is not null,
            UnionCarrierDelegateType = isGeneralUnion ? unionArm ?? functionType : null,
        };
    }

    private static bool HasUnboundPropagation(object root)
    {
        return BodyWalker.DescendantsAndSelf(root).OfType<ResultPropagationExpression>().Any(propagation => propagation.FailureReturn.TargetType is null);
    }

    /// <summary>
    /// A block body's result is read off its <c>return</c> statements where no target supplies one, which
    /// is why the block is bound BEFORE the type is known. A body that returns nothing is void.
    /// </summary>
    private static Expression BindBlockBodied(
        LambdaExpressionNode node,
        BlockNode bodyNode,
        List<LocalVariable> parameters,
        bool isStatic,
        bool isAsync,
        LambdaPromises promises,
        IMistType? returnType,
        TypeResolution? bodyTarget,
        IMistType? unionArm,
        bool isGeneralUnion,
        BindingContext ctx,
        BuilderContext context)
    {
        var body = new Block(bodyNode);

        // A nested block inherits the enclosing ReturnType where it is handed none, which is right for
        // a block and wrong for a lambda: an untargeted lambda's returns answer to it alone.
        var enclosingReturn = ctx.ReturnType;
        var enclosingReturnFailed = ctx.ReturnTypeIsFailed;
        var enclosingExitCode = ctx.ExitCodeType;
        ctx.ReturnType = bodyTarget?.Type;
        ctx.ReturnTypeIsFailed = bodyTarget?.IsFailed == true;
        ctx.ExitCodeType = null;

        try
        {
            BodyBinder.BindNestedBlock(body, ctx.Scope, ctx, context, bodyTarget?.Type);
        }
        finally
        {
            ctx.ReturnType = enclosingReturn;
            ctx.ReturnTypeIsFailed = enclosingReturnFailed;
            ctx.ExitCodeType = enclosingExitCode;
        }

        if(ctx.LambdaReadings.TypingOf(node) is { } read)
        {
            _ = SettleReturns(body, bodyTarget?.Type, context, ctx.Scope, value => PositionArguments.Typed(value, read, ctx, context));
        }

        var produced = returnType is { } declared && !isAsync
            ? declared
            : InferredReturnType(body, node, context, ctx.Scope)
                ?? context.Resolver.LookupWellKnown(WellKnownTypes.Void)
            ;

        var lambdaReturn = returnType
            ?? (isAsync ? context.Resolver.ConstructTask(produced) : produced);

        if(returnType is null && bodyTarget?.IsFailed != true && produced is not ErrorType && HasUnboundPropagation(body))
        {
            return BindBlockBodied(node, bodyNode, parameters, isStatic, isAsync, promises, lambdaReturn, new TypeResolution(produced), unionArm, isGeneralUnion, ctx, context);
        }

        var functionType = FunctionTypeOf(parameters, lambdaReturn, promises, context);
        return new LambdaExpression(
            node, parameters, result: null, body, isStatic, functionType)
        {
            IsAsync = isAsync,
            IsPure = promises.IsPure,
            IsLocal = promises.IsLocal,
            IsTargetTyped = returnType is not null,
            UnionCarrierDelegateType = isGeneralUnion ? unionArm ?? functionType : null,
        };
    }

    /// <summary>
    /// Pure when written so or when the target is: the type is the pure one either way, so a lambda in a
    /// pure slot needs no conversion into it, and one written <c>pure</c> in a plain slot converts out.
    /// </summary>
    private static IMistType FunctionTypeOf(
        List<LocalVariable> parameters, IMistType returnType, LambdaPromises promises, BuilderContext context)
    {
        return context.ProgramModel.TypeInterner.GetOrCreateFunctionType(
            parameters.ConvertAll(parameter => parameter.Type), returnType, promises.IsPure || promises.TargetIsPure);
    }

    private readonly record struct LambdaPromises(bool IsPure, bool IsLocal, bool TargetIsPure);

    /// <summary>
    /// The type a braced body produces, read off its own <c>return</c> statements. Shared with the
    /// async BLOCK expression, which is the same question about the same shape -- a braced body with no
    /// declared result -- reached through different syntax.
    /// </summary>
    internal static IMistType? InferredReturnType(Block body, SyntaxNode node, BuilderContext context, Scope? scope = null)
    {
        var values = Returns(body).Select(returned => returned.Value).OfType<Expression>().ToList();
        if(values.Count == 0)
        {
            return null;
        }

        var common = CommonTypeInference.Infer(values, context.Resolver.LookupWellKnown, context.ProgramModel.TypeInterner);
        common = common is null ? CommonLeavingType(values, body, context) : CaptureScope.Leaving(common, body, context.ProgramModel.TypeInterner);
        if(common is null)
        {
            var (first, other) = CommonTypeInference.Disagreement(values);
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LambdaReturnsNoCommonType, node, null, DiagnosticSnapshot.Type(first), DiagnosticSnapshot.Type(other));
            return ErrorType.Instance;
        }

        if(common is not ErrorType)
        {
            _ = SettleReturns(body, common, context, scope);
        }

        return common;
    }

    private static IMistType? CommonLeavingType(List<Expression> values, Block body, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var leaving = values.ConvertAll(value => CaptureScope.Leaving(value.Type, body, interner) is var left && ReferenceEquals(left, value.Type)
            ? value : new ImplicitConversionExpression(value.Node, value, left, []));
        return CommonTypeInference.Infer(leaving, context.Resolver.LookupWellKnown, interner);
    }

    private static Statement SettleReturns(
        Statement statement, IMistType? target, BuilderContext context, Scope? scope, Func<Expression, Expression>? typed = null)
    {
        switch(statement)
        {
            case ReturnStatement returned:
                var returnTarget = returned.TargetType ?? target;
                return new ReturnStatement(
                    returned.Value is { } value ? ImplicitConversions.At(typed?.Invoke(value) ?? value, returnTarget, context.ProgramModel.TypeInterner, scope is null ? null : (scope, context)) : null,
                    returnTarget, returned.IsRef)
                {
                    Node = returned.Node,
                };

            case Block block:
                block.Statements = block.Statements.Select(nested => SettleReturns(nested, target, context, scope, typed)).ToList();
                break;

            case IfStatement branch:
                return new IfStatement(
                    branch.Condition, (Block)SettleReturns(branch.ThenBranch, target, context, scope, typed),
                    branch.ElseBranch is { } otherwise ? SettleReturns(otherwise, target, context, scope, typed) : null, branch.ConditionBinds);

            case WhileStatement loop:
                _ = SettleReturns(loop.Body, target, context, scope, typed);
                break;

            case ForStatement loop:
                _ = SettleReturns(loop.Body, target, context, scope, typed);
                break;

            case ForEachStatement loop:
                _ = SettleReturns(loop.Body, target, context, scope, typed);
                break;

            case WithBlockStatement scoped:
                _ = SettleReturns(scoped.Body, target, context, scope, typed);
                break;
        }

        return statement;
    }

    /// <summary>
    /// Every <c>return</c> reachable in the lambda's own body. A NESTED lambda is not descended into: its
    /// returns answer to it and not to this one, which is the only reason this walk cannot simply visit
    /// every statement.
    /// </summary>
    internal static IEnumerable<ReturnStatement> Returns(Statement statement)
    {
        switch(statement)
        {
            case ReturnStatement returned:
                yield return returned;
                break;

            case Block block:
                foreach(var nested in block.Statements)
                {
                    foreach(var inner in Returns(nested))
                    {
                        yield return inner;
                    }
                }

                break;

            case IfStatement branch:
                foreach(var inner in Returns(branch.ThenBranch))
                {
                    yield return inner;
                }

                if(branch.ElseBranch is { } elseBranch)
                {
                    foreach(var inner in Returns(elseBranch))
                    {
                        yield return inner;
                    }
                }

                break;

            case WhileStatement loop:
                foreach(var inner in Returns(loop.Body))
                {
                    yield return inner;
                }

                break;

            case ForStatement loop:
                foreach(var inner in Returns(loop.Body))
                {
                    yield return inner;
                }

                break;

            case ForEachStatement loop:
                foreach(var inner in Returns(loop.Body))
                {
                    yield return inner;
                }

                break;

            case WithBlockStatement scoped:
                foreach(var inner in Returns(scoped.Body))
                {
                    yield return inner;
                }

                break;
        }
    }

    private static List<LocalVariable>? DeclareParameters(
        List<DeclaredParameter> declared,
        IReadOnlyList<IMistType>? parameterTypes,
        bool signatureIsFailed,
        BodyScope scope,
        BindingContext ctx,
        BuilderContext context)
    {
        var parameters = new List<LocalVariable>(declared.Count);

        for(var i = 0; i < declared.Count; i++)
        {
            TypeResolution? resolution = null;
            if(declared[i].Type is { } typeRef)
            {
                resolution = context.Resolver.ResolveWithFailure(typeRef, ctx.Scope);
            }
            else if(parameterTypes?[i] is { } inferred)
            {
                resolution = new TypeResolution(inferred, PriorFailure.InTypeSlot(inferred, signatureIsFailed));
            }

            var type = resolution?.Type;

            if(type is null)
            {
                if(!signatureIsFailed)
                {
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.LambdaParameterNeedsAType, declared[i].Node, null, new NameValue(declared[i].Name));
                }

                return null;
            }

            var local = new LocalVariable(declared[i].Name, type) { TypeIsFailed = resolution?.IsFailed == true };
            scope.DeclareLocal(local, declared[i].Node, context.Diagnostics, declared[i].NameSpan);
            parameters.Add(local);
        }

        return parameters;
    }

    private static List<DeclaredParameter> ParameterNodes(LambdaParameterListNode? parameterList)
    {
        if(parameterList is SingleImplicitParamLambdaParameterListNode single)
        {
            return [new DeclaredParameter(single.Name.Lexeme, null, single, single.Name.Span)];
        }

        if(parameterList is not ParenthesizedLambdaParamsLambdaParameterListNode { Params: { } list })
        {
            return [];
        }

        var declared = new List<DeclaredParameter>();

        foreach(var parameter in GrammarRepetition.LeadAndRepeated(list.LambdaParam, list.LambdaParams))
        {
            declared.Add(parameter switch
            {
                TypedLambdaParamLambdaParamNode typed =>
                    new DeclaredParameter(typed.Name.Lexeme, typed.Type, typed, typed.Name.Span),
                UntypedLambdaParamLambdaParamNode untyped =>
                    new DeclaredParameter(untyped.Name.Lexeme, null, untyped, untyped.Name.Span),
                _ => new DeclaredParameter("", null, parameter, null),
            });
        }

        return declared;
    }

    private static (IReadOnlyList<LambdaModifierNode> Modifiers,
        LambdaParameterListNode? Params,
        ExpressionNode? ExpressionBody,
        BlockNode? BlockBody) Parts(LambdaExpressionNode node)
    {
        return node switch
        {
            ExpressionLambdaLambdaExpressionNode expression =>
                (expression.Modifiers, expression.Params, expression.Body, null),
            BlockLambdaLambdaExpressionNode block =>
                (block.Modifiers, block.Params, null, block.Body),
            _ => ([], null, null, null),
        };
    }
}