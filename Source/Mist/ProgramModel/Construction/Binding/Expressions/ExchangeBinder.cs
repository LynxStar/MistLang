using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using StormSyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The exchange operators. Each operand is bound as a location both read and written, at the type its
/// storage was declared with, whatever a <c>??=</c> narrowed its reads to.
/// </summary>
internal static class ExchangeBinder
{
    public static ReplaceExpression BindReplace(
        StormSyntaxNode node, VoidCoalescingNode slotNode, ExpressionNode valueNode, BindingContext ctx, BuilderContext context)
    {
        var slot = Operand(slotNode, ctx, context);

        Expression value;
        using(ctx.PushTargetType(slot.Type))
        {
            value = ExpressionBinder.BindExpression(valueNode, ctx, context);
        }

        return new ReplaceExpression(node, slot, Stored(value, slot, context), slot.Type);
    }

    public static Statement BindStatement(ExchangeStatementNode node, BindingContext ctx, BuilderContext context)
    {
        if(node.Operator.Lexeme == ":=:")
        {
            var left = Operand(node.Left, ctx, context);
            var right = Operand(node.Right, ctx, context);
            return new ExpressionStatement(new SwapExpression(node, left, right, context.Resolver.LookupWellKnown(WellKnownTypes.Void)));
        }

        var target = Operand(node.Left, ctx, context);
        var taken = Taken(node.Right, ctx, context);
        return new ExpressionStatement(new AssignmentExpression(node, target, Stored(taken, target, context), target.Type));
    }

    public static LocalDeclarationStatement BindDeclaration(TakeDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        var (name, typeNode, specifier, isReadonly, source) = node switch
        {
            TypedTakeDeclarationTakeDeclarationStatementNode typed => (typed.Name, typed.Type, typed.OwnershipSpecifier, typed.ReadonlyModifier is not null, typed.Source),
            InferredTakeDeclarationTakeDeclarationStatementNode inferred => (inferred.Name, null, inferred.OwnershipSpecifier, inferred.ReadonlyModifier is not null, inferred.Source),
            _ => throw new InvalidOperationException($"ICE: no take declaration binds a {node.GetType().Name}."),
        };

        TypeResolution? declared = typeNode is null ? null : context.Resolver.ResolveWithFailure(typeNode, ctx.Scope);
        var taken = Taken(source, ctx, context);
        var local = new LocalVariable(name.Lexeme, declared?.Type ?? taken.Type)
        {
            IsDiscard = name.Lexeme == "_",
            IsRef = MemberTypeBuilder.IsRefSpecifier(specifier),
            IsReadonly = isReadonly || specifier is ReadonlyRefSpecifierOwnershipSpecifierNode,
            Ownership = MemberTypeBuilder.ResolveOwnership(specifier),
            InfersOwnership = declared is null && specifier is null,
            IsFailed = declared?.IsFailed == true || PriorFailure.Of(taken),
            FailureSource = taken,
        };

        ctx.Scope.DeclareLocal(local, node, context.Diagnostics, name.Span);
        return new LocalDeclarationStatement(local, taken);
    }

    private static ReplaceExpression Taken(VoidCoalescingNode sourceNode, BindingContext ctx, BuilderContext context)
    {
        var source = Operand(sourceNode, ctx, context);
        return new ReplaceExpression(sourceNode, source, new DefaultExpression(sourceNode, source.Type), source.Type, isTake: true);
    }

    private static Expression Operand(VoidCoalescingNode node, BindingContext ctx, BuilderContext context)
    {
        Expression operand;
        using(ctx.PushWriteTarget(AssignmentTargets.AccessNodeOf(node), StorageAccess.ReadWrite))
        {
            operand = OperatorBinder.BindVoidCoalescing(node, ctx, context);
        }

        if(operand is not LocalReferenceExpression { Local: var local } reference)
        {
            return operand;
        }

        if(ctx.Scope is BodyScope body)
        {
            body.Narrow(local, null);
        }

        return reference.IsNarrowed ? new LocalReferenceExpression(reference.Node, local) : reference;
    }

    private static Expression Stored(Expression value, Expression slot, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var converted = ImplicitConversions.At(NewtypeLiterals.Admit(value, slot.Type, interner)!, slot.Type, interner);
        return OwnedProvenance.At(context.ProgramModel.Clones, OwnedProvenance.OwnershipOf(slot), converted);
    }
}