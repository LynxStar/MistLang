using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using StormSyntaxNode = Storm.Runtime.SyntaxNode;
using StormToken = Storm.Runtime.Token;

namespace Mist.ProgramModel.Construction.Binding;

internal static class StatementBinder
{
    public static Statement BindStatement(StatementNode statement, BindingContext ctx, BuilderContext context)
    {
        if(statement is WhileStatementStatementNode or ForStatementStatementNode or ForeachStatementStatementNode)
        {
            BodyScope.Forget(ctx.Scope, OperandFacts.RefArgumentNames(statement));
        }

        return statement switch
        {
            VariableDeclarationStatementStatementNode or UninitializedVariableStatementStatementNode =>
                BindVariableDeclaration(statement, ctx, context),
            ReturnStatementStatementNode returnStatement => BindReturn(returnStatement.ReturnStatement, ctx, context),
            IfStatementStatementNode ifStatement => BindIf(ifStatement.IfStatement, ctx, context),
            WhileStatementStatementNode whileStatement => BindWhile(whileStatement.WhileStatement, ctx, context),
            ForStatementStatementNode forStatement => BindFor(forStatement.ForStatement, ctx, context),
            ForeachStatementStatementNode foreachStatement => BindForEach(foreachStatement.ForeachStatement, ctx, context),
            BreakStatementStatementNode => new BreakStatement { Node = statement },
            RefRebindStatementStatementNode rebind => RefRebindBinder.Bind(rebind.RefRebind, ctx, context),
            ExpressionStatementStatementNode exprStatement => BindExpressionStatement(exprStatement, ctx, context),
            BlockStatementStatementNode nestedBlock => BindNestedBlock(nestedBlock.BlockStatement, ctx, context),
            WithVarBlockStatementStatementNode withVarBlock => BindWithBinding(
                withVarBlock.WithVarBlockStatement,
                withVarBlock.WithVarBlockStatement.Name,
                withVarBlock.WithVarBlockStatement.Initializer,
                withVarBlock.WithVarBlockStatement.Body,
                withVarBlock.WithVarBlockStatement.Body.Statements,
                ctx,
                context),
            WithBlockStatementStatementNode withBlock => BindWithBlock(
                withBlock.WithBlockStatement, ctx, context),
            ReadonlyBlockStatementStatementNode readonlyBlock => BindNestedBlock(
                readonlyBlock.ReadonlyBlock.Body, ctx, context, isReadonly: true),
            LocalFunctionDeclarationStatementStatementNode localFunction => LocalFunctionBinder.BindBody(
                localFunction.LocalFunction, ctx, context),
            ExchangeStatementStatementNode exchange => ExchangeBinder.BindStatement(exchange.Exchange, ctx, context),
            TakeDeclarationStatementStatementNode take => ExchangeBinder.BindDeclaration(take.TakeDeclaration, ctx, context),
            _ => new UnsupportedStatement(statement),
        };
    }

    /// <summary>
    /// <c>T x;</c>, a declaration with no initializer. The local is DECLARED anyway -- that is what
    /// makes every later assignment and read resolve -- and whether it holds a value before it is
    /// read is a judgement on the finished body, not a reason to leave the name unbound.
    /// </summary>
    private static Statement BindUninitialized(
        UninitializedVariableDeclarationNode node, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var resolution = context.Resolver.ResolveWithFailure(node.Type, ctx.Scope, values);
        var isRef = MemberTypeBuilder.IsRefSpecifier(node.OwnershipSpecifier);

        if(isRef)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.RefLocalNeedsInitializer, node, null, new NameValue(node.Name.Lexeme));
        }

        var ownership = MemberTypeBuilder.ResolveOwnership(node.OwnershipSpecifier);
        var local = new LocalVariable(node.Name.Lexeme, resolution.Type)
        {
            TypeIsFailed = resolution.IsFailed,
            IsFailed = isRef,
            IsRef = isRef,
            IsReadonly = DeclarationBinding.IsReadonlyBinding(hasReadonlyModifier: false, node.OwnershipSpecifier),
            Ownership = ownership,
            WrittenOwnership = ownership,
            DeclarationNode = node,
        };

        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, node.Name.Span);
        return new LocalDeclarationStatement(local, initializer: null) { Captures = values.Captures };
    }

    internal static bool ScopesTheTail(StatementNode node)
    {
        return DeclarationBinding.TailForm(node) != WithTailForm.None;
    }

    /// <summary>
    /// The DECLARATION forms of <c>with</c>, whose body is whatever follows them in the enclosing
    /// block. Null when this statement is not one, which is how the block binder tells them apart
    /// without knowing their shapes.
    /// </summary>
    internal static Statement? BindWithDeclaration(
        BlockNode enclosingNode,
        StatementNode node,
        IReadOnlyList<StatementNode> rest,
        BindingContext ctx,
        BuilderContext context)
    {
        return (DeclarationBinding.TailForm(node), node) switch
        {
            (WithTailForm.Inferred, WithVarDeclarationStatementStatementNode declaration) => BindWithBinding(
                declaration.WithVarDeclaration,
                declaration.WithVarDeclaration.Name,
                declaration.WithVarDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context),
            (WithTailForm.Typed, WithTypedDeclarationStatementStatementNode typed) => BindWithBinding(
                typed.WithTypedDeclaration,
                typed.WithTypedDeclaration.Name,
                typed.WithTypedDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context,
                WrittenKey(typed.WithTypedDeclaration.Type, ctx, context)),

            (WithTailForm.Discard, WithDiscardDeclarationStatementStatementNode discard) => BindWithBinding(
                discard.WithDiscardDeclaration,
                name: null,
                discard.WithDiscardDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context,
                WrittenKey(discard.WithDiscardDeclaration.Type, ctx, context)),

            (WithTailForm.Push, WithPushStatementStatementNode push) => BindWithBinding(
                push.WithPushStatement,
                name: null,
                push.WithPushStatement.Value,
                enclosingNode,
                rest,
                ctx,
                context),

            _ => null,
        };
    }

    /// <summary>
    /// A null <paramref name="name"/> is the discard and push forms, which scope no name; a null
    /// <paramref name="written"/> keys on the value's own type. The scope is created either way, because
    /// the tail is the statement's BODY whether or not anything new is visible in it.
    /// </summary>
    private static Statement BindWithBinding(
        StormSyntaxNode declaration,
        StormToken? name,
        ExpressionNode initializer,
        BlockNode bodyNode,
        IReadOnlyList<StatementNode> body,
        BindingContext ctx,
        BuilderContext context,
        (TypeResolution Resolution, IReadOnlyList<SlotCapture> Captures)? written = null)
    {
        var keyType = written?.Resolution;
        var value = BindKeyed(initializer, keyType?.Type, ctx, context, keyType?.IsFailed == true);
        var scope = new BodyScope(ctx.Scope);
        LocalVariable? local = null;

        if(name is { } named)
        {
            local = new LocalVariable(named.Lexeme, keyType?.Type ?? value.Type) { IsFailed = keyType?.IsFailed == true || PriorFailure.Of(value), FailureSource = value, IsContextBound = true };
            scope.DeclareLocal(local, declaration, context.Diagnostics, named.Span);
        }

        var block = BodyBinder.BindStatementList(bodyNode, body, scope, ctx, context);
        return new WithBlockStatement(value, block, local, keyType?.Type) { Captures = written?.Captures ?? [], DeclarationNode = declaration };
    }

    private static (TypeResolution Resolution, IReadOnlyList<SlotCapture> Captures) WrittenKey(TypeReferenceNode type, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);

        return (context.Resolver.ResolveWithFailure(type, ctx.Scope, values), values.Captures);
    }

    private static Expression BindKeyed(
        ExpressionNode initializer, IMistType? keyType, BindingContext ctx, BuilderContext context, bool isFailed = false)
    {
        Expression value;
        using(ctx.PushTargetType(keyType, isFailed))
        {
            value = ExpressionBinder.BindExpression(initializer, ctx, context);
        }

        if(keyType is null)
        {
            return value;
        }

        var interner = context.ProgramModel.TypeInterner;
        return ImplicitConversions.At(NewtypeLiterals.Admit(value, keyType, interner, (ctx.Scope, context))!, keyType, interner, (ctx.Scope, context));
    }

    private static Statement BindWithBlock(
        WithBlockStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var value = ExpressionBinder.BindExpression(node.Expression, ctx, context);
        return new WithBlockStatement(value, BindNestedBlock(node.Body, ctx, context));
    }

    private static Block BindNestedBlock(
        BlockNode node, BindingContext ctx, BuilderContext context, bool isReadonly = false)
    {
        var block = new Block(node) { IsReadonly = isReadonly };
        BodyBinder.BindNestedBlock(block, new BodyScope(ctx.Scope), ctx, context);
        return block;
    }

    /// <summary>
    /// An <c>else</c> block carries the negation of the <c>if</c>'s condition into its own scope, so a
    /// guard that excludes a divisor in its then-branch proves the complement here, which is what a
    /// checked helper's final fall-through relies on.
    /// </summary>
    private static Block BindElseBlock(
        BlockNode node, Expression condition, BindingContext ctx, BuilderContext context)
    {
        var scope = new BodyScope(ctx.Scope);
        OperandFacts.Learn(ctx, scope, condition, holds: false);
        var block = new Block(node);
        BodyBinder.BindNestedBlock(block, scope, ctx, context);
        return block;
    }

    private static ExpressionStatement BindExpressionStatement(ExpressionStatementStatementNode statement, BindingContext ctx, BuilderContext context)
    {
        var expression = ExpressionBinder.BindExpression(statement.ExpressionStatement.Expression, ctx, context);

        if(expression is AssignmentExpression { Target: LocalReferenceExpression { Local: var local } } assignment && ctx.Scope is BodyScope body)
        {
            if(assignment.IsCoalescing && OptionalUnion.ContainsVoid(local.Type) && !OptionalUnion.ContainsVoid(assignment.Value.Type))
            {
                body.Narrow(local, OptionalLifting.NonVoidPortion(local.Type, context.ProgramModel.TypeInterner));
            }
            else if(!assignment.IsCoalescing && (OptionalUnion.ContainsVoid(assignment.Value.Type) || OptionalUnion.IsVoid(assignment.Value.Type)))
            {
                body.Narrow(local, null);
            }
        }

        return new ExpressionStatement(expression) { IsExplicitDiscard = statement.ExpressionStatement.Discard is not null };
    }

    private static Statement BindVariableDeclaration(StatementNode statement, BindingContext ctx, BuilderContext context)
    {
        return (DeclarationBinding.LocalForm(statement), statement) switch
        {
            (LocalDeclarationForm.Typed, VariableDeclarationStatementStatementNode { VariableDeclaration: TypedVariableDeclarationVariableDeclarationStatementNode typed }) =>
                BindTypedDeclaration(typed, ctx, context),
            (LocalDeclarationForm.Inferred, VariableDeclarationStatementStatementNode { VariableDeclaration: InferredVariableDeclarationVariableDeclarationStatementNode inferred }) =>
                BindLocalDeclaration(inferred, inferred.Name, inferred.Initializer, null,
                    inferred.OwnershipSpecifier, inferred.ReadonlyModifier is not null, ctx, context),
            (LocalDeclarationForm.InferredTuple, VariableDeclarationStatementStatementNode { VariableDeclaration: VarTupleDeconstructionVariableDeclarationStatementNode inferredTuple }) =>
                BindInferredDeconstruction(inferredTuple, ctx, context),
            (LocalDeclarationForm.TypedTuple, VariableDeclarationStatementStatementNode { VariableDeclaration: TypedTupleDeconstructionVariableDeclarationStatementNode typedTuple }) =>
                BindTypedDeconstruction(typedTuple, ctx, context),
            (LocalDeclarationForm.Uninitialized, UninitializedVariableStatementStatementNode uninitialized) =>
                BindUninitialized(uninitialized.UninitializedVariable, ctx, context),
            _ => new UnsupportedStatement(statement),
        };
    }

    private static LocalDeclarationStatement BindTypedDeclaration(
        TypedVariableDeclarationVariableDeclarationStatementNode typed, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        var declared = context.Resolver.ResolveWithFailure(typed.Type, ctx.Scope, values);

        return BindLocalDeclaration(
            typed, typed.Name, typed.Initializer, declared, typed.OwnershipSpecifier, typed.ReadonlyModifier is not null, ctx, context, values.Captures);
    }

    private static LocalDeclarationStatement BindLocalDeclaration(
        StormSyntaxNode node, StormToken name, ExpressionNode? initializerNode, TypeResolution? declared,
        OwnershipSpecifierNode? specifier, bool hasReadonlyModifier, BindingContext ctx, BuilderContext context,
        IReadOnlyList<SlotCapture>? captures = null)
    {
        Expression? initializer = null;
        if(initializerNode is not null)
        {
            initializer = BindKeyed(initializerNode, declared?.Type, ctx, context, declared?.IsFailed == true);
        }

        var written = MemberTypeBuilder.ResolveOwnership(specifier);
        var ownership = written;
        if(ownership == OwnershipKind.Unrestricted && initializer is not null
            && ResultTransfers.Payloads(initializer.Type).Count > 0 && ResultTransfers.IsOwned(initializer)
            && ResultTransfers.Discipline(initializer.Type) == SubstructuralDiscipline.None)
        {
            ownership = OwnershipKind.Owned;
        }

        var local = new LocalVariable(name.Lexeme, declared?.Type ?? initializer!.Type)
        {
            IsDiscard = DeclarationBinding.IsDiscard(name.Lexeme),
            IsRef = MemberTypeBuilder.IsRefSpecifier(specifier),
            IsReadonly = DeclarationBinding.IsReadonlyBinding(hasReadonlyModifier, specifier),
            Ownership = ownership,
            WrittenOwnership = written,
            DeclarationNode = node,
            InfersOwnership = declared is null && specifier is null,
            TypeIsFailed = declared?.IsFailed ?? (initializer is not null && AssignmentTargets.HasFailedType(initializer)),
            IsFailed = initializer is not null && PriorFailure.Of(initializer),
            FailureSource = initializer,
            Referent = MemberTypeBuilder.IsRefSpecifier(specifier) ? initializer : null,
        };
        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, name.Span);

        if(ctx.Scope is BodyScope body)
        {
            OperandFacts.Declared(ctx, body, local, initializer);

            if(local.IsRef && initializer is not null && ArgumentBinder.StorageRoot(initializer) is ({ } referent, var whole))
            {
                body.Alias(local, referent, whole);
            }
        }

        return new LocalDeclarationStatement(local, initializer is null ? null : OwnedProvenance.At(context.ProgramModel.Clones, ownership, initializer, local.IsRef))
        {
            Captures = captures ?? [],
        };
    }

    /// <summary>
    /// <c>var (a, b) = source;</c>. Each target takes the type of the element it reads, so a target over
    /// an <c>unknown</c> element is itself <c>unknown</c> and narrows from there.
    /// </summary>
    private static Statement BindInferredDeconstruction(
        VarTupleDeconstructionVariableDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var initializer = ExpressionBinder.BindExpression(node.Initializer, ctx, context);
        var names = GrammarRepetition.LeadAndRepeated(node.FirstName, node.RestNames);

        var source = CheckDeconstructionSource(initializer, names.Count, node, context);
        var isReadonly = DeclarationBinding.IsReadonlyBinding(node.ReadonlyModifier is not null, specifier: null);
        var targets = new List<LocalVariable>(names.Count);

        for(var i = 0; i < names.Count; i++)
        {
            var plan = PlanDeconstructionTarget(initializer, source.Elements, i);
            var local = new LocalVariable(names[i].Lexeme, plan.Type)
            {
                IsReadonly = isReadonly,
                IsFailed = plan.IsFailed,
            };
            ctx.Scope.DeclareLocal(local, node, context.Diagnostics, names[i].Span);
            targets.Add(local);
        }

        return DeclarationBinding.Complete(source.Status, [], initializer is TupleLiteralExpression) == DeconstructionResult.Inferred
            ? new TupleDeconstructionStatement(targets, initializer)
            : new UnsupportedStatement(node);
    }

    /// <summary>
    /// <c>(int a, string b) = source;</c>. The declared target types are assembled into a tuple and
    /// pushed as the initializer's target type, so a tuple LITERAL on the right binds each of its
    /// elements against the target that will hold it.
    /// </summary>
    private static Statement BindTypedDeconstruction(
        TypedTupleDeconstructionVariableDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var elementNodes = GrammarRepetition.TwoLeadsAndRepeated(
            node.First, node.Rest, node.TupleDeconstructionElements);

        var values = new SlotValueBinder(ctx, context);
        var resolutions = elementNodes.ConvertAll(
            element => context.Resolver.ResolveWithFailure(element.Type, ctx.Scope, values));
        var declaredTypes = resolutions.ConvertAll(resolution => resolution.Type);
        var interner = context.ProgramModel.TypeInterner;
        var targetType = interner.GetOrCreateTupleType(declaredTypes);

        Expression initializer;
        using(ctx.PushTargetType(targetType, tupleElements: resolutions))
        {
            initializer = ExpressionBinder.BindExpression(node.Initializer, ctx, context);
        }

        var source = CheckDeconstructionSource(initializer, elementNodes.Count, node, context);
        var isReadonly = DeclarationBinding.IsReadonlyBinding(node.ReadonlyModifier is not null, specifier: null);
        var targets = new List<LocalVariable>(elementNodes.Count);

        for(var i = 0; i < elementNodes.Count; i++)
        {
            var plan = PlanDeconstructionTarget(initializer, source.Elements, i, resolutions[i]);
            var local = new LocalVariable(elementNodes[i].Name.Lexeme, plan.Type)
            {
                DeclarationNode = elementNodes[i],
                IsReadonly = isReadonly,
                TypeIsFailed = plan.TypeIsFailed,
                IsFailed = plan.IsFailed,
            };
            ctx.Scope.DeclareLocal(local, elementNodes[i], context.Diagnostics, elementNodes[i].Name.Span);
            targets.Add(local);
        }

        var result = DeclarationBinding.Complete(source.Status, resolutions, initializer is TupleLiteralExpression);
        if(result == DeconstructionResult.Unsupported)
        {
            return new UnsupportedStatement(node);
        }

        if(result == DeconstructionResult.TypedLiteral)
        {
            var converted = ImplicitConversions.AtTupleElements((TupleLiteralExpression)initializer, targetType, interner, (ctx.Scope, context));
            return new TupleDeconstructionStatement(targets, converted) { HasExplicitTypes = true, Captures = values.Captures };
        }

        var conversions = source.Elements!.Select((element, i) => ImplicitConversions.At(
            new ElementReadExpression(node.Initializer, element), declaredTypes[i], interner, (ctx.Scope, context)) as ImplicitConversionExpression).ToList();

        return new TupleDeconstructionStatement(targets, initializer, conversions) { HasExplicitTypes = true, Captures = values.Captures };
    }

    private static DeconstructionSource CheckDeconstructionSource(
        Expression initializer, int targetCount, StormSyntaxNode node, BuilderContext context)
    {
        var source = DeclarationBinding.CheckSource(initializer.Type, PriorFailure.Of(initializer), targetCount);
        if(source.Status == DeconstructionSourceStatus.NotTuple)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DeconstructionSourceNotATuple, node, null, DiagnosticSnapshot.Type(initializer.Type));
        }
        else if(source.Status == DeconstructionSourceStatus.WrongArity)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DeconstructionArityMismatch, node, null, DiagnosticSnapshot.Type(initializer.Type),
                new QuantityValue(source.ActualCount), new QuantityValue(targetCount));
        }

        return source;
    }

    private static DeconstructionTarget PlanDeconstructionTarget(
        Expression initializer, IReadOnlyList<IMistType>? elementTypes, int index, TypeResolution? declared = null)
    {
        var elementFailed = elementTypes is not null
            && initializer is TupleLiteralExpression literal && PriorFailure.Of(literal.Elements[index]);
        return DeclarationBinding.PlanTarget(elementTypes?[index], ErrorType.Instance, declared?.Type, declared?.IsFailed == true, elementFailed);
    }

    private static Statement BindReturn(ReturnStatementNode returnStatement, BindingContext ctx, BuilderContext context)
    {
        if(returnStatement.Value is null)
        {
            return new ReturnStatement(value: null, targetType: ctx.ReturnType) { Node = returnStatement };
        }

        var target = ctx.ExitCodeType ?? ctx.ReturnType;

        Expression value;
        using(ctx.PushTargetType(target, ctx.ExitCodeType is null && ctx.ReturnTypeIsFailed))
        {
            value = ExpressionBinder.BindExpression(returnStatement.Value, ctx, context);
        }

        if(!ctx.InLambda)
        {
            value = NewtypeLiterals.Admit(value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context))!;
        }

        value = ImplicitConversions.At(value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));

        return new ReturnStatement(value, target, returnStatement.RefKeyword is not null) { IsExitCode = ctx.ExitCodeType is not null, Node = returnStatement };
    }

    private static IfStatement BindIf(IfStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var thenScope = new BodyScope(ctx.Scope);
        var condition = BindConditionInto(node.Condition, thenScope, ctx, context);
        var conditionBinds = thenScope.Locals.Count > 0;

        OperandFacts.Learn(ctx, thenScope, condition, holds: true);

        var thenBlock = new Block(node.ThenBranch);
        BodyBinder.BindNestedBlock(thenBlock, thenScope, ctx, context);

        Statement? elseBranch = null;
        if(node.ElseBranch is not null)
        {
            elseBranch = node.ElseBranch switch
            {
                ElseIfElseClauseNode elseIf => BindIf(elseIf.ElseIf, ctx, context),
                ElseBlockElseClauseNode elseBlock => BindElseBlock(elseBlock.ElseBlock, condition, ctx, context),
                _ => null,
            };
        }

        return new IfStatement(condition, thenBlock, elseBranch, conditionBinds);
    }

    private static WhileStatement BindWhile(WhileStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var bodyScope = new BodyScope(ctx.Scope);
        var condition = BindConditionInto(node.Condition, bodyScope, ctx, context);
        var conditionBinds = bodyScope.Locals.Count > 0;

        OperandFacts.Learn(ctx, bodyScope, condition, holds: true);

        var body = new Block(node.Body);
        BodyBinder.BindNestedBlock(body, bodyScope, ctx, context);

        return new WhileStatement(condition, body, conditionBinds);
    }

    /// <summary>
    /// Binds a condition into the scope of the body it guards, which is built BEFORE it rather than
    /// after. That ordering is what a pattern's binding needs: declared as the condition binds, it
    /// reaches the rest of the condition and the guarded block, and nothing else -- not the else
    /// branch, not the statements following. Grafting the variable onto the block after binding the
    /// condition in the enclosing scope would hide it from the rest of its own condition.
    /// </summary>
    private static Expression BindConditionInto(
        ExpressionNode node, BodyScope scope, BindingContext ctx, BuilderContext context)
    {
        var enclosing = ctx.Scope;
        ctx.Scope = scope;
        var condition = ExpressionBinder.BindExpression(node, ctx, context);
        ctx.Scope = enclosing;

        return AsCondition(condition, scope, context);
    }

    internal static Expression AsCondition(Expression condition, Scope scope, BuilderContext context)
    {
        return ImplicitConversions.DeclaredAt(condition, context.Resolver.LookupWellKnown(WellKnownTypes.Boolean), context.ProgramModel.TypeInterner, (scope, context));
    }

    private static ForStatement BindFor(ForStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var forScope = new BodyScope(ctx.Scope);
        var previousScope = ctx.Scope;
        ctx.Scope = forScope;

        Statement? initializer = null;
        if(node.Initializer is not null)
        {
            initializer = BindForInitializer(node.Initializer, ctx, forScope, context);
        }

        Expression? condition = null;
        if(node.Condition is not null)
        {
            condition = AsCondition(ExpressionBinder.BindExpression(node.Condition, ctx, context), ctx.Scope, context);
        }

        Expression? iterator = null;
        if(node.Iterator is not null)
        {
            iterator = ExpressionBinder.BindExpression(node.Iterator, ctx, context);
        }

        var body = new Block(node.Body);
        BodyBinder.BindNestedBlock(body, new BodyScope(forScope), ctx, context);

        ctx.Scope = previousScope;
        return new ForStatement(initializer, condition, iterator, body);
    }

    private static Statement BindForInitializer(ForInitializerNode node, BindingContext ctx, BodyScope forScope, BuilderContext context)
    {
        switch(node)
        {
            case ForInitializerVariableDeclarationForInitializerNode typed:
                {
                    var values = new SlotValueBinder(ctx, context);
                    return BindLocalDeclaration(
                        typed, typed.Name, typed.Initializer,
                        context.Resolver.ResolveWithFailure(typed.VariableDeclaration, forScope, values),
                        null, false, ctx, context, values.Captures);
                }

            case ForInitializerVarDeclarationForInitializerNode varDecl:
                return BindLocalDeclaration(
                    varDecl, varDecl.Name, varDecl.Initializer, null, null, false, ctx, context);

            case ForInitializerTypedTakeForInitializerNode or ForInitializerInferredTakeForInitializerNode:
                return ExchangeBinder.BindDeclaration(node, ctx, context);

            case ForInitializerExpressionForInitializerNode expr:
                {
                    var expression = ExpressionBinder.BindExpression(expr.Expression, ctx, context);
                    return new ExpressionStatement(expression);
                }

            default:
                // The initializer node rather than the enclosing `for`, since it is the part that
                // went unbound and so the part worth pointing a diagnostic at.
                return new UnsupportedStatement(node);
        }
    }

    private static ForEachStatement BindForEach(ForeachStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var foreachScope = new BodyScope(ctx.Scope);

        var values = new SlotValueBinder(ctx, context);
        IMistType variableType;
        Expression collection;
        StormToken variableName;
        BlockNode bodyNode;
        var typeIsFailed = false;
        bool failed;
        switch(node)
        {
            case TypedForeachForeachStatementNode typed:
                var resolution = context.Resolver.ResolveWithFailure(typed.Type, foreachScope, values);
                variableType = resolution.Type;
                collection = ExpressionBinder.BindExpression(typed.Collection, ctx, context);
                typeIsFailed = resolution.IsFailed;
                failed = PriorFailure.Of(collection);
                variableName = typed.Name;
                bodyNode = typed.Body;
                break;

            case VarForeachForeachStatementNode varForeach:
                collection = ExpressionBinder.BindExpression(varForeach.Collection, ctx, context);
                variableType = EnumerableElement.FromClr(collection.Type, context) ?? ErrorType.Instance;
                if(variableType is ErrorType && collection.Type is not ErrorType
                    && !PriorFailure.RejectedNewtype(collection.Type) && !PriorFailure.InTypeSlot(collection.Type, collection))
                {
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ForEachElementNotInferable, varForeach.Collection, null, DiagnosticSnapshot.Type(collection.Type));
                }

                failed = variableType is ErrorType
                    && (collection.Type is not ErrorType || PriorFailure.Of(collection));
                variableName = varForeach.Name;
                bodyNode = varForeach.Body;
                break;

            default:
                return new ForEachStatement(
                    new LocalVariable("_", ErrorType.Instance),
                    new UnresolvedExpression(node),
                    new Block(null!));
        }

        // Read-only as C#'s iteration variable is. It is emitted as an ordinary local, so Roslyn cannot be
        // the one to refuse a reassignment.
        var variable = new LocalVariable(variableName.Lexeme, variableType)
        {
            DeclarationNode = node,
            IsDiscard = variableName.Lexeme == "_",
            IsReadonly = true,
            IsIterationVariable = true,
            TypeIsFailed = typeIsFailed,
            IsFailed = failed,
        };
        foreachScope.DeclareLocal(variable, node, context.Diagnostics, variableName.Span);

        var body = new Block(bodyNode);
        BodyBinder.BindNestedBlock(body, new BodyScope(foreachScope), ctx, context);

        var conversion = EnumerableElement.FromClr(collection.Type, context) is { } element
            ? ImplicitConversions.At(new ElementReadExpression(collection.Node, element), variableType, context.ProgramModel.TypeInterner, (ctx.Scope, context)) as ImplicitConversionExpression
            : null;

        var members = EnumerableElement.Members(collection.Type, node, ctx.Scope, context);

        return new ForEachStatement(variable, collection, body, conversion)
        {
            Captures = values.Captures,
            GetEnumerator = members.GetEnumerator,
            MoveNext = members.MoveNext,
            Current = members.Current,
        };
    }
}