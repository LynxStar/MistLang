using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal static class ContextBinder
{
    public static Statement? BindTail(
        BlockNode enclosingNode, StatementNode node, IReadOnlyList<StatementNode> rest, BindingContext ctx, BuilderContext context)
    {
        return StructuredContextBinding.Tail(node) is { } declaration
            ? (Statement)StructuredContextBinding.Bind(declaration, enclosingNode, rest, new ContextSteps(ctx, context))
            : null;
    }

    public static Statement BindVariableBlock(WithVarBlockStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)StructuredContextBinding.VariableBlock(node, new ContextSteps(ctx, context));
    }

    public static Statement BindBlock(WithBlockStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)StructuredContextBinding.Block(node, new ContextSteps(ctx, context));
    }

    public static Expression BindKeyed(
        ExpressionNode initializer, IMistType? keyType, bool isFailed, BindingContext ctx, BuilderContext context)
    {
        return (Expression)StructuredContextBinding.Keyed(initializer, keyType, isFailed, new KeyedSteps(ctx, context));
    }

    private class KeyedSteps(BindingContext ctx, BuilderContext context) : IKeyedSteps
    {
        protected BindingContext Ctx { get; } = ctx;

        protected BuilderContext Context { get; } = context;

        public IFailureValue BindInitializer(ExpressionNode node, IMistType? target, bool targetFailed)
        {
            using var frame = Ctx.PushTargetType(target, targetFailed);
            return ExpressionBinder.BindExpression(node, Ctx, Context);
        }

        public IFailureValue Admit(IFailureValue value, IMistType key)
        {
            return NewtypeLiterals.Admit((Expression)value, key, Context.ProgramModel.TypeInterner, (Ctx.Scope, Context))!;
        }

        public IFailureValue Convert(IFailureValue value, IMistType key)
        {
            return ImplicitConversions.At((Expression)value, key, Context.ProgramModel.TypeInterner, (Ctx.Scope, Context));
        }
    }

    private sealed class ContextSteps(BindingContext ctx, BuilderContext context) : KeyedSteps(ctx, context), IContextSteps
    {
        private IReadOnlyList<SlotCapture> captures = [];
        private BodyScope scope = null!;
        private LocalVariable? local;

        public TypeResolution ResolveKey(TypeReferenceNode node)
        {
            var values = new SlotValueBinder(Ctx, Context);
            var resolution = Context.Resolver.ResolveWithFailure(node, Ctx.Scope, values);
            captures = values.Captures;
            return resolution;
        }

        public IFailureValue BindValue(ExpressionNode node)
        {
            return ExpressionBinder.BindExpression(node, Ctx, Context);
        }

        public bool Failed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public void OpenScope()
        {
            scope = new BodyScope(Ctx.Scope);
        }

        public void Publish(SyntaxNode node, Token name, IMistType localType, bool isFailed, IFailureValue source)
        {
            local = new LocalVariable(name.Lexeme, localType) { IsFailed = isFailed, FailureSource = (Expression)source, IsContextBound = true };
            scope.DeclareLocal(local, node, Context.Diagnostics, name.Span);
        }

        public object BindBody(BlockNode node, IReadOnlyList<StatementNode> statements)
        {
            return BodyBinder.BindStatementList(node, statements, scope, Ctx, Context);
        }

        public object BindBlock(BlockNode node)
        {
            return StatementBinder.BindNestedBlock(node, Ctx, Context);
        }

        public object Complete(SyntaxNode? node, IFailureValue value, IMistType? key, object body)
        {
            return new WithBlockStatement((Expression)value, (Block)body, local, key) { Captures = captures, DeclarationNode = node };
        }
    }
}