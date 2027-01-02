using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class ExchangeBinder
{
    public static Expression BindReplace(
        SyntaxNode node, VoidCoalescingNode slotNode, ExpressionNode valueNode, BindingContext ctx, BuilderContext context)
    {
        return (Expression)ExchangeBinding.Replace(node, slotNode, valueNode, new Steps(ctx, context));
    }

    public static Statement BindStatement(ExchangeStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)ExchangeBinding.Statement(node, new Steps(ctx, context));
    }

    public static LocalDeclarationStatement BindDeclaration(TakeDeclarationStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (LocalDeclarationStatement)ExchangeBinding.Declaration(node, new Steps(ctx, context));
    }

    public static LocalDeclarationStatement BindDeclaration(ForInitializerNode node, BindingContext ctx, BuilderContext context)
    {
        return (LocalDeclarationStatement)ExchangeBinding.Declaration(node, new Steps(ctx, context));
    }

    private sealed class Steps(BindingContext ctx, BuilderContext context) : IExchangeSteps
    {
        public ExchangeOperand ReadWrite(VoidCoalescingNode node)
        {
            using var access = ctx.PushWriteTarget(AssignmentTargets.AccessNodeOf(node), StorageAccess.ReadWrite);
            var operand = OperatorBinder.BindVoidCoalescing(node, ctx, context, out var rejected);
            return new ExchangeOperand(operand, rejected);
        }

        public bool IsNarrowed(IFailureValue operand)
        {
            return operand is LocalReferenceExpression { IsNarrowed: true };
        }

        public IFailureValue DeclaredRead(IFailureValue operand)
        {
            var reference = (LocalReferenceExpression)operand;
            return new LocalReferenceExpression(reference.Node, reference.Local);
        }

        public void WidenLocal(IFailureValue operand)
        {
            if(ctx.Scope is BodyScope body && operand is LocalReferenceExpression reference)
            {
                body.Narrow(reference.Local, null);
            }
        }

        public IFailureValue BindValue(ExpressionNode node, IFailureValue slot)
        {
            var target = (Expression)slot;
            using var frame = ctx.PushTargetType(AssignmentTargets.ContextualTypeOf(target), AssignmentTargets.HasFailedType(target));
            return ExpressionBinder.BindExpression(node, ctx, context);
        }

        public IMistType ReplacementType(IFailureValue slot, IFailureValue value)
        {
            return BorrowedElements.ReplacementType((Expression)slot, (Expression)value);
        }

        public IMistType? DisplacedType(IFailureValue slot)
        {
            return BorrowedElements.DisplacedLoan((Expression)slot)?.ReferentType;
        }

        public IFailureValue Admit(IFailureValue value, IMistType target)
        {
            return NewtypeLiterals.Admit((Expression)value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context))!;
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            return ImplicitConversions.At((Expression)value, target, context.ProgramModel.TypeInterner, (ctx.Scope, context));
        }

        public IFailureValue Replacement(SyntaxNode node, IFailureValue slot, IFailureValue value, IMistType result, bool isTake)
        {
            return new ReplaceExpression(node, (Expression)slot, (Expression)value, result, isTake);
        }

        public bool ContainsVoid(IMistType subject)
        {
            return OptionalUnion.ContainsVoid(subject);
        }

        public IFailureValue Absence(SyntaxNode node, IMistType subject)
        {
            return new VoidLiteralExpression(node, VoidReading.Absence, subject);
        }

        public IFailureValue DefaultValue(SyntaxNode node, IMistType subject)
        {
            return new DefaultExpression(node, subject);
        }

        public IMistType VoidType()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.Void);
        }

        public object Swap(SyntaxNode node, IFailureValue left, IFailureValue right, IMistType result)
        {
            return new ExpressionStatement(new SwapExpression(node, (Expression)left, (Expression)right, result));
        }

        public object Assign(SyntaxNode node, IFailureValue target, IFailureValue value)
        {
            return new ExpressionStatement(new AssignmentExpression(node, (Expression)target, (Expression)value, target.Type));
        }

        public TypeResolution Resolve(TypeReferenceNode node)
        {
            return context.Resolver.ResolveWithFailure(node, ctx.Scope);
        }

        public bool Failed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public object Declare(SyntaxNode node, Token name, IMistType localType, bool isDiscard, bool isRef, bool isReadonly,
            OwnershipKind ownership, bool infersOwnership, bool isFailed, IFailureValue taken)
        {
            var initializer = (Expression)taken;
            var local = new LocalVariable(name.Lexeme, localType)
            {
                IsDiscard = isDiscard,
                IsRef = isRef,
                IsReadonly = isReadonly,
                Ownership = ownership,
                WrittenOwnership = ownership,
                DeclarationNode = node,
                InfersOwnership = infersOwnership,
                IsFailed = isFailed,
                FailureSource = initializer,
            };

            ctx.Scope.DeclareLocal(local, node, context.Diagnostics, name.Span);
            return new LocalDeclarationStatement(local, initializer);
        }

        public object UnknownDeclaration(SyntaxNode node)
        {
            throw new InvalidOperationException($"ICE: no take declaration binds a {node.GetType().Name}.");
        }
    }
}