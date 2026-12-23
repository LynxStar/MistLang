using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using StormSyntaxNode = Storm.Runtime.SyntaxNode;
using StormToken = Storm.Runtime.Token;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Each operand is bound as a location both read and written, at the type its storage was declared with,
/// whatever a <c>??=</c> narrowed its reads to.
/// </summary>
internal static class ExchangeBinder
{
    public static Expression BindReplace(
        StormSyntaxNode node, VoidCoalescingNode slotNode, ExpressionNode valueNode, BindingContext ctx, BuilderContext context)
    {
        var slot = Operand(slotNode, ctx, context, out var rejectedTypeArguments);
        if(rejectedTypeArguments)
        {
            return slot;
        }

        Expression value;
        using(ctx.PushTargetType(AssignmentTargets.ContextualTypeOf(slot), AssignmentTargets.HasFailedType(slot)))
        {
            value = ExpressionBinder.BindExpression(valueNode, ctx, context);
        }

        Widen(ctx, slot);
        var target = BorrowedElements.ReplacementType(slot, value);
        var interner = context.ProgramModel.TypeInterner;
        value = ImplicitConversions.At(NewtypeLiterals.Admit(value, target, interner, (ctx.Scope, context))!, target, interner, (ctx.Scope, context));
        return new ReplaceExpression(node, slot, value, BorrowedElements.DisplacedLoan(slot)?.ReferentType ?? slot.Type);
    }

    public static Statement BindStatement(ExchangeStatementNode node, BindingContext ctx, BuilderContext context)
    {
        if(node.Operator.Lexeme == ":=:")
        {
            var left = Operand(node.Left, ctx, context);
            var right = Operand(node.Right, ctx, context);
            Widen(ctx, left, right);
            return new ExpressionStatement(new SwapExpression(node, left, right, context.Resolver.LookupWellKnown(WellKnownTypes.Void)));
        }

        var target = Operand(node.Left, ctx, context);
        var taken = Taken(node.Right, ctx, context);
        Widen(ctx, target, taken.Slot);
        return new ExpressionStatement(new AssignmentExpression(node, target, Stored(taken, target, ctx.Scope, context), target.Type));
    }

    public static LocalDeclarationStatement BindDeclaration(TakeDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return node switch
        {
            TypedTakeDeclarationTakeDeclarationStatementNode typed
                => BindDeclaration(node, typed.Name, typed.Type, typed.OwnershipSpecifier, typed.ReadonlyModifier is not null, typed.Source, ctx, context),
            InferredTakeDeclarationTakeDeclarationStatementNode inferred
                => BindDeclaration(node, inferred.Name, null, inferred.OwnershipSpecifier, inferred.ReadonlyModifier is not null, inferred.Source, ctx, context),
            _ => throw new InvalidOperationException($"ICE: no take declaration binds a {node.GetType().Name}."),
        };
    }

    public static LocalDeclarationStatement BindDeclaration(ForInitializerNode node, BindingContext ctx, BuilderContext context)
    {
        return node switch
        {
            ForInitializerTypedTakeForInitializerNode typed => BindDeclaration(node, typed.Name, typed.Type, null, false, typed.Source, ctx, context),
            ForInitializerInferredTakeForInitializerNode inferred => BindDeclaration(node, inferred.Name, null, null, false, inferred.Source, ctx, context),
            _ => throw new InvalidOperationException($"ICE: no take declaration binds a {node.GetType().Name}."),
        };
    }

    private static LocalDeclarationStatement BindDeclaration(
        StormSyntaxNode node, StormToken name, TypeReferenceNode? typeNode, OwnershipSpecifierNode? specifier, bool isReadonly, VoidCoalescingNode source,
        BindingContext ctx, BuilderContext context)
    {
        TypeResolution? declared = typeNode is null ? null : context.Resolver.ResolveWithFailure(typeNode, ctx.Scope);
        var taken = Taken(source, ctx, context);
        Widen(ctx, taken.Slot);
        var local = new LocalVariable(name.Lexeme, declared?.Type ?? taken.Type)
        {
            IsDiscard = name.Lexeme == "_",
            IsRef = MemberTypeBuilder.IsRefSpecifier(specifier),
            IsReadonly = isReadonly || specifier is ReadonlyRefSpecifierOwnershipSpecifierNode,
            Ownership = MemberTypeBuilder.ResolveOwnership(specifier),
            WrittenOwnership = MemberTypeBuilder.ResolveOwnership(specifier),
            DeclarationNode = node,
            InfersOwnership = specifier is null,
            IsFailed = declared?.IsFailed == true || PriorFailure.Of(taken),
            FailureSource = taken,
        };

        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, name.Span);
        return new LocalDeclarationStatement(local, taken);
    }

    private static ReplaceExpression Taken(VoidCoalescingNode sourceNode, BindingContext ctx, BuilderContext context)
    {
        var source = Operand(sourceNode, ctx, context);
        var fill = OptionalUnion.ContainsVoid(source.Type)
            ? new VoidLiteralExpression(sourceNode, VoidReading.Absence, source.Type)
            : (Expression)new DefaultExpression(sourceNode, source.Type);
        return new ReplaceExpression(sourceNode, source, fill, source.Type, isTake: true);
    }

    private static Expression Operand(VoidCoalescingNode node, BindingContext ctx, BuilderContext context)
    {
        return Operand(node, ctx, context, out _);
    }

    private static Expression Operand(VoidCoalescingNode node, BindingContext ctx, BuilderContext context, out bool rejectedTypeArguments)
    {
        Expression operand;
        using(ctx.PushWriteTarget(AssignmentTargets.AccessNodeOf(node), StorageAccess.ReadWrite))
        {
            operand = OperatorBinder.BindVoidCoalescing(node, ctx, context, out rejectedTypeArguments);
        }

        return operand is LocalReferenceExpression { IsNarrowed: true } reference ? new LocalReferenceExpression(reference.Node, reference.Local) : operand;
    }

    private static void Widen(BindingContext ctx, params Expression[] operands)
    {
        if(ctx.Scope is not BodyScope body)
        {
            return;
        }

        foreach(var operand in operands)
        {
            if(operand is LocalReferenceExpression { Local: var local })
            {
                body.Narrow(local, null);
            }
        }
    }

    private static Expression Stored(Expression value, Expression slot, Scope scope, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        return ImplicitConversions.At(NewtypeLiterals.Admit(value, slot.Type, interner, (scope, context))!, slot.Type, interner, (scope, context));
    }
}