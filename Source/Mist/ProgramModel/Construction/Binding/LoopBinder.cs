using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal static class LoopBinder
{
    public static Statement BindFor(ForStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)LoopBinding.BindFor(node, new ForSteps(ctx, context));
    }

    public static Statement BindForeach(ForeachStatementNode node, BindingContext ctx, BuilderContext context)
    {
        return (Statement)LoopBinding.BindForeach(node, new ForeachSteps(ctx, context));
    }

    private abstract class LoopBodySteps(BindingContext ctx, BuilderContext context) : BodySteps(ctx, context), ILoopBodySteps
    {
        protected IReadOnlyList<SlotCapture> Captures { get; private set; } = [];

        public TypeResolution ResolveType(TypeReferenceNode node, IClosingScope scope)
        {
            var values = new SlotValueBinder(Ctx, Context);
            var resolution = Context.Resolver.ResolveWithFailure(node, (BodyScope)scope, values);
            Captures = values.Captures;
            return resolution;
        }
    }

    private sealed class ForSteps(BindingContext ctx, BuilderContext context) : LoopBodySteps(ctx, context), IForSteps
    {
        public IBoundStatement Declare(SyntaxNode node, Token name, ExpressionNode initializer, TypeResolution? declared)
        {
            return StatementBinder.BindLocalDeclaration(node, name, initializer, declared, null, false, Ctx, Context, Captures);
        }

        public IBoundStatement Take(ForInitializerNode node)
        {
            return ExchangeBinder.BindDeclaration(node, Ctx, Context);
        }

        public IBoundStatement Evaluate(IFailureValue value)
        {
            return new ExpressionStatement((Expression)value);
        }

        public IBoundStatement Unsupported(ForInitializerNode node)
        {
            return new UnsupportedStatement(node);
        }

        public IBoundStatement CompleteFor(IBoundStatement? initializer, IFailureValue? condition, IFailureValue? iterator, IBoundStatement body)
        {
            return new ForStatement((Statement?)initializer, (Expression?)condition, (Expression?)iterator, (Block)body);
        }
    }

    private sealed class ForeachSteps(BindingContext ctx, BuilderContext context) : LoopBodySteps(ctx, context), IForeachSteps
    {
        private LocalVariable local = null!;
        private ImplicitConversionExpression? conversion;
        private EnumerationMembers members;

        public bool Failed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public bool HoldsFailure(IFailureValue value)
        {
            return PriorFailure.InTypeSlot(value.Type, (Expression)value);
        }

        public bool IsRejected(IMistType subject)
        {
            return PriorFailure.RejectedNewtype(subject);
        }

        public bool IsError(IMistType subject)
        {
            return subject is ErrorType;
        }

        public IMistType MissingElement()
        {
            return ErrorType.Instance;
        }

        public IMistType? Element(IMistType collection)
        {
            return EnumerableElement.FromClr(collection, Context);
        }

        public void ReportNoElement(ExpressionNode node, IMistType collection)
        {
            Context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ForEachElementNotInferable, node, null, DiagnosticSnapshot.Type(collection));
        }

        public void Publish(ForeachStatementNode node, IterationVariable variable, IClosingScope scope)
        {
            local = new LocalVariable(variable.Name.Lexeme, variable.Type)
            {
                DeclarationNode = node,
                IsDiscard = variable.IsDiscard,
                IsReadonly = variable.IsReadonly,
                IsIterationVariable = true,
                TypeIsFailed = variable.TypeIsFailed,
                IsFailed = variable.IsFailed,
            };
            ((BodyScope)scope).DeclareLocal(local, node, Context.Diagnostics, variable.Name.Span);
        }

        public void ConvertElement(IFailureValue collection, IMistType element, IMistType target)
        {
            conversion = ImplicitConversions.At(
                new ElementReadExpression(((Expression)collection).Node, element), target, Context.ProgramModel.TypeInterner, (Ctx.Scope, Context)) as ImplicitConversionExpression;
        }

        public void SelectMembers(ForeachStatementNode node, IMistType collection)
        {
            members = EnumerableElement.Members(collection, node, Ctx.Scope, Context);
        }

        public IBoundStatement CompleteForeach(IFailureValue collection, IBoundStatement body)
        {
            return new ForEachStatement(local, (Expression)collection, (Block)body, conversion)
            {
                Captures = Captures,
                GetEnumerator = members.GetEnumerator,
                MoveNext = members.MoveNext,
                Current = members.Current,
            };
        }

        public IBoundStatement Unresolved(ForeachStatementNode node)
        {
            return new ForEachStatement(new LocalVariable("_", ErrorType.Instance), new UnresolvedExpression(node), new Block(null!));
        }
    }
}