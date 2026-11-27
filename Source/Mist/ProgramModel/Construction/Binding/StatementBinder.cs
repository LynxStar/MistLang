using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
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
        return statement switch
        {
            VariableDeclarationStatementStatementNode declaration => BindVariableDeclaration(declaration, ctx, context),
            ReturnStatementStatementNode returnStatement => BindReturn(returnStatement.ReturnStatement, ctx, context),
            IfStatementStatementNode ifStatement => BindIf(ifStatement.IfStatement, ctx, context),
            WhileStatementStatementNode whileStatement => BindWhile(whileStatement.WhileStatement, ctx, context),
            ForStatementStatementNode forStatement => BindFor(forStatement.ForStatement, ctx, context),
            ForeachStatementStatementNode foreachStatement => BindForEach(foreachStatement.ForeachStatement, ctx, context),
            BreakStatementStatementNode => new BreakStatement(),
            ExpressionStatementStatementNode exprStatement => BindExpressionStatement(exprStatement, ctx, context),
            BlockStatementStatementNode nestedBlock => BindNestedBlock(nestedBlock.BlockStatement, ctx, context),
            UninitializedVariableStatementStatementNode uninitialized => BindUninitialized(
                uninitialized.UninitializedVariable, ctx, context),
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
        var resolution = context.Resolver.ResolveWithFailure(node.Type, ctx.Scope);
        var isRef = MemberTypeBuilder.IsRefSpecifier(node.OwnershipSpecifier);

        if(isRef)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.RefLocalNeedsInitializer, node, null, new NameValue(node.Name.Lexeme));
        }

        var ownership = MemberTypeBuilder.ResolveOwnership(node.OwnershipSpecifier);
        var local = new LocalVariable(node.Name.Lexeme, resolution.Type)
        {
            IsFailed = resolution.IsFailed || isRef,
            IsRef = isRef,
            IsReadonly = IsReadonlyBinding(hasReadonlyModifier: false, node.OwnershipSpecifier),
            Ownership = ownership,
            WrittenOwnership = ownership,
            DeclarationNode = node,
            InfersOwnership = node.OwnershipSpecifier is null,
        };

        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, node.Name.Span);
        return new LocalDeclarationStatement(local, initializer: null);
    }

    internal static bool ScopesTheTail(StatementNode node)
    {
        return node is WithVarDeclarationStatementStatementNode
            or WithTypedDeclarationStatementStatementNode
            or WithDiscardDeclarationStatementStatementNode
            or WithPushStatementStatementNode;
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
        return node switch
        {
            WithVarDeclarationStatementStatementNode declaration => BindWithBinding(
                declaration.WithVarDeclaration,
                declaration.WithVarDeclaration.Name,
                declaration.WithVarDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context),
            WithTypedDeclarationStatementStatementNode typed => BindWithBinding(
                typed.WithTypedDeclaration,
                typed.WithTypedDeclaration.Name,
                typed.WithTypedDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context,
                context.Resolver.ResolveWithFailure(typed.WithTypedDeclaration.Type, ctx.Scope)),

            // The discard and push forms scope nothing, so they name no local; they differ only in
            // whether the key was written or is the value's own.
            WithDiscardDeclarationStatementStatementNode discard => BindWithBinding(
                discard.WithDiscardDeclaration,
                name: null,
                discard.WithDiscardDeclaration.Initializer,
                enclosingNode,
                rest,
                ctx,
                context,
                context.Resolver.ResolveWithFailure(discard.WithDiscardDeclaration.Type, ctx.Scope)),

            WithPushStatementStatementNode push => BindWithBinding(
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
    /// The four declaration forms of <c>with</c>, which differ only in whether a name is bound and
    /// whether the key type is written. A null <paramref name="name"/> is the discard and push forms,
    /// which scope no name; a null <paramref name="keyType"/> takes the value's own.
    /// <para>
    /// The scope is created either way, because the tail is the statement's BODY whether or not
    /// anything new is visible in it.
    /// </para>
    /// </summary>
    private static Statement BindWithBinding(
        StormSyntaxNode declaration,
        StormToken? name,
        ExpressionNode initializer,
        BlockNode bodyNode,
        IReadOnlyList<StatementNode> body,
        BindingContext ctx,
        BuilderContext context,
        TypeResolution? keyType = null)
    {
        var value = BindKeyed(initializer, keyType?.Type, ctx, context, keyType?.IsFailed == true);
        var scope = new BodyScope(ctx.Scope);
        LocalVariable? local = null;

        if(name is { } named)
        {
            local = new LocalVariable(named.Lexeme, keyType?.Type ?? value.Type) { IsFailed = keyType?.IsFailed == true || PriorFailure.Of(value), FailureSource = value, IsContextBound = true };
            scope.DeclareLocal(local, declaration, context.Diagnostics, named.Span);
        }

        var block = BodyBinder.BindStatementList(bodyNode, body, scope, ctx, context);
        return new WithBlockStatement(value, block, local, keyType?.Type);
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
        return ImplicitConversions.At(NewtypeLiterals.Admit(value, keyType, interner)!, keyType, interner);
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
            if(assignment.IsCoalescing && OptionalUnion.InnerType(local.Type) is { } inner && !OptionalUnion.ContainsVoid(assignment.Value.Type))
            {
                body.Narrow(local, inner);
            }
            else if(!assignment.IsCoalescing && (OptionalUnion.ContainsVoid(assignment.Value.Type) || OptionalUnion.IsVoid(assignment.Value.Type)))
            {
                body.Narrow(local, null);
            }
        }

        return new ExpressionStatement(expression);
    }

    /// <summary>
    /// A binding's <c>readonly</c>, from either shape it parses into. The grammar's greedy
    /// <c>READONLY?</c> sits ahead of the specifier, so <c>readonly ref</c> normally arrives as the
    /// token plus a bare ref specifier -- but the combined <c>ReadonlyRefSpecifier</c> alternative
    /// exists, and testing only one of the two would miss half the spellings.
    /// </summary>
    private static bool IsReadonlyBinding(bool hasReadonlyModifier, OwnershipSpecifierNode? specifier)
    {
        return hasReadonlyModifier || specifier is ReadonlyRefSpecifierOwnershipSpecifierNode;
    }

    private static Statement BindVariableDeclaration(VariableDeclarationStatementStatementNode statement, BindingContext ctx, BuilderContext context)
    {
        return statement.VariableDeclaration switch
        {
            TypedVariableDeclarationVariableDeclarationStatementNode typed => BindLocalDeclaration(
                                typed, typed.Name, typed.Initializer,
                                context.Resolver.ResolveWithFailure(typed.Type, ctx.Scope),
                                typed.OwnershipSpecifier, typed.ReadonlyModifier is not null, ctx, context),
            InferredVariableDeclarationVariableDeclarationStatementNode inferred => BindLocalDeclaration(
                                inferred, inferred.Name, inferred.Initializer, null,
                                inferred.OwnershipSpecifier, inferred.ReadonlyModifier is not null, ctx, context),
            VarTupleDeconstructionVariableDeclarationStatementNode inferredTuple => BindInferredDeconstruction(inferredTuple, ctx, context),
            TypedTupleDeconstructionVariableDeclarationStatementNode typedTuple => BindTypedDeconstruction(typedTuple, ctx, context),
            _ => new UnsupportedStatement(statement),
        };
    }

    private static LocalDeclarationStatement BindLocalDeclaration(
        StormSyntaxNode node, StormToken name, ExpressionNode? initializerNode, TypeResolution? declared,
        OwnershipSpecifierNode? specifier, bool hasReadonlyModifier, BindingContext ctx, BuilderContext context)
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
            IsDiscard = name.Lexeme == "_",
            IsRef = MemberTypeBuilder.IsRefSpecifier(specifier),
            IsReadonly = IsReadonlyBinding(hasReadonlyModifier, specifier),
            Ownership = ownership,
            WrittenOwnership = written,
            DeclarationNode = node,
            InfersOwnership = specifier is null,
            IsFailed = declared?.IsFailed == true || (initializer is not null && PriorFailure.Of(initializer)),
            FailureSource = initializer,
        };
        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, name.Span);

        if(ctx.Scope is BodyScope body)
        {
            OperandFacts.Declared(ctx, body, local, initializer);
        }

        return new LocalDeclarationStatement(local, initializer is null ? null : OwnedProvenance.At(context.ProgramModel.Clones, ownership, initializer, local.IsRef, local));
    }

    /// <summary>
    /// <c>var (a, b) = source;</c>. Each target takes the type of the element it reads, so a target over
    /// an <c>unknown</c> element is itself <c>unknown</c> and narrows from there.
    /// </summary>
    private static Statement BindInferredDeconstruction(
        VarTupleDeconstructionVariableDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var names = GrammarRepetition.LeadAndRepeated(node.FirstName, node.RestNames);
        LiteralBinder.MarkSplit(ctx, node.Initializer, names.Count);
        var initializer = ExpressionBinder.BindExpression(node.Initializer, ctx, context);

        var elementTypes = ElementTypesFor(initializer, names.Count, node, context);
        var targets = new List<LocalVariable>(names.Count);

        for(var i = 0; i < names.Count; i++)
        {
            var local = new LocalVariable(names[i].Lexeme, elementTypes?[i] ?? ErrorType.Instance)
            {
                InfersOwnership = true,
                IsFailed = elementTypes is null
                    || (initializer is TupleLiteralExpression literal && PriorFailure.Of(literal.Elements[i])),
            };
            ctx.Scope.DeclareLocal(local, node, context.Diagnostics, names[i].Span);
            targets.Add(local);
        }

        return elementTypes is null
            ? new UnsupportedStatement(node)
            : new TupleDeconstructionStatement(targets, SplitInto(initializer, targets, context)) { LeaseSplit = LeaseSplit(initializer, targets, context) };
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

        var resolutions = elementNodes.ConvertAll(
            element => context.Resolver.ResolveWithFailure(element.Type, ctx.Scope));
        var declaredTypes = resolutions.ConvertAll(resolution => resolution.Type);

        Expression initializer;
        LiteralBinder.MarkSplit(ctx, node.Initializer, elementNodes.Count);
        using(ctx.PushTargetType(context.ProgramModel.TypeInterner.GetOrCreateTupleType(declaredTypes)))
        {
            initializer = ExpressionBinder.BindExpression(node.Initializer, ctx, context);
        }

        var elementTypes = ElementTypesFor(initializer, elementNodes.Count, node, context);
        var interner = context.ProgramModel.TypeInterner;
        var targets = new List<LocalVariable>(elementNodes.Count);

        for(var i = 0; i < elementNodes.Count; i++)
        {
            var local = new LocalVariable(elementNodes[i].Name.Lexeme, declaredTypes[i])
            {
                InfersOwnership = true,
                IsFailed = resolutions[i].IsFailed || elementTypes is null
                    || (initializer is TupleLiteralExpression literal && PriorFailure.Of(literal.Elements[i])),
            };
            ctx.Scope.DeclareLocal(local, elementNodes[i], context.Diagnostics, elementNodes[i].Name.Span);
            targets.Add(local);
        }

        if(elementTypes is null || resolutions.Any(resolution => resolution.IsFailed))
        {
            return new UnsupportedStatement(node);
        }

        var conversions = elementTypes.Select((element, i) => ImplicitConversions.At(
            new ElementReadExpression(node.Initializer, element), declaredTypes[i], interner) as ImplicitConversionExpression).ToList();

        return new TupleDeconstructionStatement(targets, SplitInto(initializer, targets, context), conversions) { LeaseSplit = LeaseSplit(initializer, targets, context) };
    }

    /// <summary>
    /// Each target is a local of its own, so the element it takes is judged as that local's value: a split literal's
    /// element passes through <see cref="OwnedProvenance.At"/> for its target, and a Lease of an owned tuple is taken
    /// apart into a clone of each owned element (ownership-v3 Requirements 6.5 and 10.5).
    /// </summary>
    private static Expression SplitInto(Expression initializer, IReadOnlyList<LocalVariable> targets, BuilderContext context)
    {
        var clones = context.ProgramModel.Clones;

        if(initializer is TupleLiteralExpression literal && literal.Elements.Count == targets.Count)
        {
            var elements = literal.Elements.Select((element, i) => OwnedTypes.IsOwnedValue(element.Type, clones)
                ? OwnedProvenance.At(clones, OwnershipKind.Unrestricted, element, into: targets[i]) : element).ToList();
            return elements.SequenceEqual(literal.Elements)
                ? literal
                : new TupleLiteralExpression(literal.Node, elements, literal.ElementNames, literal.Type) { IsTargetTyped = literal.IsTargetTyped };
        }

        if(initializer is LocalReferenceExpression { Local: var lease } && (lease.Ownership is OwnershipKind.Borrowed or OwnershipKind.Frozen ? !lease.IsRef : lease is { IsRef: true, IsReadonly: true } || lease.Parameter?.Modifier is { IsRef: true, IsReadonly: true }))
        {
            return Cloned(initializer, targets.Count, from: null, clones) ?? initializer;
        }

        return initializer;
    }

    private static TupleLiteralExpression? LeaseSplit(Expression initializer, IReadOnlyList<LocalVariable> targets, BuilderContext context)
    {
        return initializer is LocalReferenceExpression { Local: var candidate } && LocalOwnership.IsCandidate(candidate, context.ProgramModel.Clones)
            ? Cloned(initializer, targets.Count, candidate, context.ProgramModel.Clones)
            : null;
    }

    private static TupleLiteralExpression? Cloned(Expression initializer, int count, LocalVariable? from, CloneDerivation clones)
    {
        if(initializer.Type is not ITupleType tuple || tuple.ElementTypes.Count != count || !OwnedTypes.IsOwnedValue(tuple, clones))
        {
            return null;
        }

        var elements = tuple.ElementTypes.Select((type, i) => (Expression)new MemberAccessExpression(initializer.Node, initializer, $"Item{i + 1}", type)).ToList();
        var cloned = elements.ConvertAll(element => OwnedTypes.IsOwnedValue(element.Type, clones) ? OwnedProvenance.At(clones, OwnershipKind.Owned, element) : element);
        if(!cloned.Where(element => OwnedTypes.IsOwnedValue(element.Type, clones)).All(element => element is CloneExpression))
        {
            return null;
        }

        cloned = cloned.ConvertAll(element => from is not null && element is CloneExpression clone
            ? new CloneExpression(clone.Node, clone.Source, clone.CopiesOwnedFields) { PendingFrom = from } : element);
        return new TupleLiteralExpression(initializer.Node, cloned, [.. cloned.Select(_ => (string?)null)], initializer.Type);
    }

    /// <summary>
    /// Null carries a reported source or shape failure; ErrorType alone does not prove one.
    /// </summary>
    private static IReadOnlyList<IMistType>? ElementTypesFor(
        Expression initializer, int targetCount, StormSyntaxNode node, BuilderContext context)
    {
        if(PriorFailure.Of(initializer))
        {
            return null;
        }

        if(initializer.Type is not ITupleType tuple)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DeconstructionSourceNotATuple, node, null, DiagnosticSnapshot.Type(initializer.Type, initializer.Type.Name));

            return null;
        }

        if(tuple.ElementTypes.Count != targetCount)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DeconstructionArityMismatch, node, null, DiagnosticSnapshot.Type(initializer.Type, initializer.Type.Name), new QuantityValue(tuple.ElementTypes.Count), new QuantityValue(targetCount));

            return null;
        }

        return tuple.ElementTypes;
    }

    private static Statement BindReturn(ReturnStatementNode returnStatement, BindingContext ctx, BuilderContext context)
    {
        if(returnStatement.Value is null)
        {
            return new ReturnStatement(value: null, targetType: ctx.ReturnType);
        }

        var target = ctx.ExitCodeType ?? ctx.ReturnType;

        Expression value;
        using(ctx.PushTargetType(target, ctx.ExitCodeType is null && ctx.ReturnTypeIsFailed))
        {
            value = ExpressionBinder.BindExpression(returnStatement.Value, ctx, context);
        }

        if(!ctx.InLambda)
        {
            value = NewtypeLiterals.Admit(value, target, context.ProgramModel.TypeInterner)!;
        }

        value = ImplicitConversions.At(value, target, context.ProgramModel.TypeInterner);

        if(!ctx.InLambda && ctx.ExitCodeType is null && returnStatement.RefKeyword is null && ctx.EnclosingMethod is { } member
            && (member.Modifiers.IsOwned || member.ReturnOwnership == OwnershipKind.Owned) && IsStruct(value.Type))
        {
            value = OwnedProvenance.At(context.ProgramModel.Clones, OwnershipKind.Owned, value);
        }

        return new ReturnStatement(value, target, returnStatement.RefKeyword is not null) { IsExitCode = ctx.ExitCodeType is not null };
    }

    private static bool IsStruct(IMistType type)
    {
        return OwnedTypes.Unwrapped(type) is StructType or ConstructedType { Definition: StructType };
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

        return AsCondition(condition, context);
    }

    internal static Expression AsCondition(Expression condition, BuilderContext context)
    {
        return ImplicitConversions.DeclaredAt(condition, context.Resolver.LookupWellKnown(WellKnownTypes.Boolean), context.ProgramModel.TypeInterner);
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
            condition = AsCondition(ExpressionBinder.BindExpression(node.Condition, ctx, context), context);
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
                return BindLocalDeclaration(
                    typed, typed.Name, typed.Initializer,
                    context.Resolver.ResolveWithFailure(typed.VariableDeclaration, forScope),
                    null, false, ctx, context);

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

        IMistType variableType;
        Expression collection;
        StormToken variableName;
        BlockNode bodyNode;
        bool failed;
        switch(node)
        {
            case TypedForeachForeachStatementNode typed:
                var resolution = context.Resolver.ResolveWithFailure(typed.Type, foreachScope);
                variableType = resolution.Type;
                collection = ExpressionBinder.BindExpression(typed.Collection, ctx, context);
                failed = resolution.IsFailed || PriorFailure.Of(collection);
                variableName = typed.Name;
                bodyNode = typed.Body;
                break;

            case VarForeachForeachStatementNode varForeach:
                collection = ExpressionBinder.BindExpression(varForeach.Collection, ctx, context);
                variableType = EnumerableElement.Of(collection.Type) ?? ErrorType.Instance;
                if(variableType is ErrorType && collection.Type is not ErrorType)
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

        // Read-only as C#'s iteration variable is. A loop whose element converts emits its variable as an
        // ordinary local, so Roslyn cannot be the one to refuse a reassignment.
        var variable = new LocalVariable(variableName.Lexeme, variableType) { IsDiscard = variableName.Lexeme == "_", IsReadonly = true, IsFailed = failed };
        foreachScope.DeclareLocal(variable, node, context.Diagnostics, variableName.Span);

        var body = new Block(bodyNode);
        BodyBinder.BindNestedBlock(body, new BodyScope(foreachScope), ctx, context);

        var conversion = EnumerableElement.Of(collection.Type) is { } element
            ? ImplicitConversions.At(new ElementReadExpression(collection.Node, element), variableType, context.ProgramModel.TypeInterner) as ImplicitConversionExpression
            : null;

        var members = EnumerableElement.Members(collection.Type, context.ProgramModel.TypeInterner);

        return new ForEachStatement(variable, collection, body, conversion)
        {
            GetEnumerator = members.GetEnumerator,
            MoveNext = members.MoveNext,
            Current = members.Current,
        };
    }
}