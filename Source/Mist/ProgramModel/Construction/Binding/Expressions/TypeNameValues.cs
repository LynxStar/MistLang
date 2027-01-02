using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// A type named by a whole postfix expression, with no member read or call after it, is a value: the
/// <c>Type</c> it names (type-literals Requirements 1.3 and 3.3), as <c>var t = int;</c> is. Only a
/// finished postfix can tell, because inside one the same name is the receiver of a static member.
/// A pack and a dependent parameter keep their reference, each being a value of its own already --
/// the pack's <c>Type[]</c> and the dependent parameter's domain value.
/// </summary>
internal static class TypeNameValues
{
    public static Expression AsValue(Expression bound, Scope scope, BuilderContext context)
    {
        var reference = bound as TypeReferenceExpression;
        return TypeLiteralReading.IsTypeValue(reference?.ReferencedType, TypeReading.Instance)
            ? Literal(reference!.Node, reference.ReferencedType, scope, context)
            : bound;
    }

    public static Expression Literal(SyntaxNode node, IMistType referencedType, Scope scope, BuilderContext context)
    {
        return (Expression)TypeLiteralReading.Literal(node, referencedType, new Steps(scope, context));
    }

    public static Expression Bind(TypeLiteralExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return (Expression)TypeLiteralReading.Bind(node, ctx.TargetType, new Steps(ctx.Scope, context), TypeReading.Instance);
    }

    private sealed class Steps(Scope scope, BuilderContext context) : ITypeLiteralSteps
    {
        public IMistType Resolve(TypeReferenceNode written)
        {
            return context.Resolver.Resolve(written, scope);
        }

        public bool IsFailed(IMistType resolved)
        {
            return resolved is ErrorType;
        }

        public bool IsVoid(IMistType subject)
        {
            return OptionalUnion.IsVoid(subject);
        }

        public bool ContainsVoid(IMistType subject)
        {
            return OptionalUnion.ContainsVoid(subject);
        }

        public bool RefuseOpenAttribute(SyntaxNode node, IMistType referenced)
        {
            return context.Resolver.RefuseOpenAttributeType(referenced, scope, node);
        }

        public IFailureValue Failure(SyntaxNode node)
        {
            return new ErrorExpression(node);
        }

        public IFailureValue Singleton(SyntaxNode node, IMistType unit)
        {
            return new VoidLiteralExpression(node, VoidReading.Singleton, unit);
        }

        public IFailureValue Absence(SyntaxNode node, IMistType optional)
        {
            return new VoidLiteralExpression(node, VoidReading.Absence, optional);
        }

        public IFailureValue TypeValue(SyntaxNode node, IMistType referenced)
        {
            return new TypeLiteralExpression(node, referenced, context.Resolver.LookupWellKnown(WellKnownTypes.Type));
        }
    }
}