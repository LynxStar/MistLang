using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class GenericTypeMemberBinder
{
    internal static Expression BindMemberAccess(
        GenericTypeMemberAccessExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var (member, captures) = BindMemberAccess(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);

        return Attached(member, captures, node, context);
    }

    internal static Expression BindCallee(
        GenericTypeMemberAccessExpressionPrimaryNode node, BindingContext ctx, BuilderContext context, out IReadOnlyList<SlotCapture> owed)
    {
        var (member, captures) = BindMemberAccess(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);
        owed = member is MethodGroupExpression ? captures : [];

        return member is MethodGroupExpression ? member : Attached(member, captures, node, context);
    }

    private static Expression Attached(Expression member, IReadOnlyList<SlotCapture> captures, SyntaxNode node, BuilderContext context)
    {
        return member switch
        {
            _ when captures.Count == 0 => member,
            MemberAccessExpression access => new MemberAccessExpression(
                access.Node, access.Receiver, access.MemberName, access.Type, access.TypeArguments, access.IsConditional, access.Member, access.IsFailed)
            {
                Captures = captures,
            },
            MethodGroupExpression group => group.ThroughClosing(captures),
            _ => Owned(member, captures, node, context),
        };
    }

    internal static Expression BindMethodCall(
        GenericTypeMethodCallExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var (member, captures) = BindMemberAccess(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);
        var stated = StatedMethodArguments.Bind(member, node.MethodTypeArgs, node.Member.Lexeme, node, ctx, context);

        return PostfixBinder.BindInvocation(
            node,
            stated,
            node.Arguments,
            (stated as MethodGroupExpression)?.StatedTypeArguments,
            ctx,
            context,
            captures: captures);
    }

    /// <summary>
    /// A capture belongs to the node that reads it. A member access, a call and a method group own theirs;
    /// anything else reached through the closing, a nested type among them, cannot, and the value's name is
    /// refused as it is outside a body.
    /// </summary>
    private static Expression Owned(Expression member, IReadOnlyList<SlotCapture> captures, SyntaxNode node, BuilderContext context)
    {
        if(captures.Count > 0 && member is not ErrorExpression)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SlotValueOutsideBody, node, null, new NameValue(captures[0].Name));
            return new ErrorExpression(node);
        }

        return member;
    }

    private static (Expression Member, IReadOnlyList<SlotCapture> Captures) BindMemberAccess(
        SyntaxNode node, QualifiedIdentifierNode typeNameNode, TypeArgumentListNode stated, ImmutableArray<ConstructedTypeQualifierNode> nested,
        string memberName, BindingContext ctx, BuilderContext context)
    {
        var values = new SlotValueBinder(ctx, context);
        if(!nested.IsDefaultOrEmpty)
        {
            var constructed = context.Resolver.WithValues(values,
                () => context.Resolver.ResolveConstructedReceiver(typeNameNode, stated, nested, ctx.Scope, node));
            return constructed is ErrorType
                ? (new ErrorExpression(node), [])
                : (PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, constructed), memberName, ctx, context), values.Captures);
        }

        var typeName = QualifiedNameHelper.Build(typeNameNode);
        var definition = context.Resolver.WithValues(values,
            () => context.Resolver.ResolveGenericDefinition(typeName, stated, ctx.Scope, node));

        if(definition is ErrorType)
        {
            return (new ErrorExpression(node), []);
        }

        var typeArgs = context.Resolver.BindPack(
            definition, context.Resolver.ResolveTypeArguments(stated, ctx.Scope, definition, values), node);
        var enclosing = context.Resolver.EnclosingConstruction(definition, ctx.Scope);
        if(definition is not TypeAlias)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, typeArgs, node, enclosing, ctx.Scope);
        }

        var type = definition is TypeAlias alias
            ? context.Resolver.ExpandAlias(alias, typeArgs, node, ctx.Scope)
            : context.Resolver.Construct(definition, typeArgs, ctx.Scope, enclosing);
        var receiver = new TypeReferenceExpression(node, type);

        if(definition is TypeAlias declared
            && declared.TypeParametersList.Find(parameter => parameter.ValueProperty?.Name == memberName) is { ValueProperty: { } projected })
        {
            var closing = new ConstructedType(declared, typeArgs);
            var read = new PropertyResult(projected, declared, [closing]);
            if(RefinementClosings.Refuse(closing, read, node, context.Diagnostics))
            {
                return (new MemberAccessExpression(node, receiver, projected.Name, ErrorType.Instance, member: read, isFailed: true), []);
            }

            return (new MemberAccessExpression(node, receiver, projected.Name, projected.Type, member: read)
            {
                Captures = values.Captures,
            }, []);
        }

        return (PostfixBinder.BindMemberAccess(node, receiver, memberName, ctx, context), values.Captures);
    }
}