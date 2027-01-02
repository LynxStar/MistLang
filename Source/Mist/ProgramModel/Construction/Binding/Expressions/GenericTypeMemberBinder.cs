using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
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
        var steps = new Steps(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);
        return (Expression)GenericReceivers.Bind(steps, false).Member;
    }

    internal static Expression BindCallee(
        GenericTypeMemberAccessExpressionPrimaryNode node, BindingContext ctx, BuilderContext context, out IReadOnlyList<SlotCapture> owed)
    {
        var steps = new Steps(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);
        var read = GenericReceivers.Bind(steps, true);
        owed = read.Pending ? steps.Captures : [];
        return (Expression)read.Member;
    }

    internal static Expression BindMethodCall(
        GenericTypeMethodCallExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var steps = new Steps(node, node.Type, node.TypeArgs, node.Nested, node.Member.Lexeme, ctx, context);
        return (Expression)GenericReceivers.Call(steps);
    }

    private sealed class Steps(
        SyntaxNode node, QualifiedIdentifierNode typeName, TypeArgumentListNode stated, ImmutableArray<ConstructedTypeQualifierNode> nested,
        string memberName, BindingContext ctx, BuilderContext context) : IReceiverSteps
    {
        private readonly SlotValueBinder values = new(ctx, context);

        public bool Nested => !nested.IsDefaultOrEmpty;
        public string MemberName => memberName;
        public IReadOnlyList<SlotCapture> Captures => values.Captures;
        public bool HasCaptures => Captures.Count != 0;

        public IMistType ResolveNested()
        {
            return context.Resolver.WithValues(values,
                () => context.Resolver.ResolveConstructedReceiver(typeName, stated, nested, ctx.Scope, node));
        }

        public IMistType Definition()
        {
            var name = QualifiedNameHelper.Build(typeName);
            return context.Resolver.WithValues(values,
                () => context.Resolver.ResolveGenericDefinition(name, stated, ctx.Scope, node));
        }

        public bool IsErrorType(IMistType entity)
        {
            return entity is ErrorType;
        }

        public IReadOnlyList<IMistType> Arguments(IMistType definition)
        {
            return context.Resolver.ResolveTypeArguments(stated, ctx.Scope, definition, values);
        }

        public IReadOnlyList<IMistType> Pack(IMistType definition, IReadOnlyList<IMistType> arguments)
        {
            return context.Resolver.BindPack(definition, arguments, node);
        }

        public IConstructedType? Enclosing(IMistType definition)
        {
            return context.Resolver.EnclosingConstruction(definition, ctx.Scope);
        }

        public void Record(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, arguments, node, (ConstructedType?)enclosing, ctx.Scope);
        }

        public IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
        {
            return context.Resolver.Construct(definition, arguments, ctx.Scope, (ConstructedType?)enclosing);
        }

        public IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType> arguments)
        {
            return context.Resolver.ExpandAlias((TypeAlias)alias, arguments, node, ctx.Scope);
        }

        public IProperty? Projection(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).ValueProperty;
        }

        public PropertyResult Property(ITypeAlias alias, IReadOnlyList<IMistType> arguments, IProperty projected)
        {
            return new PropertyResult(projected, alias, [new ConstructedType(alias, arguments)]);
        }

        public bool Refuse(IConstructedType closing, PropertyResult read)
        {
            return RefinementClosings.Refuse(closing, read, node, context.Diagnostics);
        }

        public IFailureValue Project(IMistType expanded, PropertyResult read)
        {
            var receiver = new TypeReferenceExpression(node, expanded);
            return new MemberAccessExpression(node, receiver, read.Declared.Name, read.Declared.Type, member: read)
            {
                Captures = Captures,
            };
        }

        public IFailureValue FailedProjection(IMistType expanded, PropertyResult read)
        {
            var receiver = new TypeReferenceExpression(node, expanded);
            return new MemberAccessExpression(node, receiver, read.Declared.Name, ErrorType.Instance, member: read, isFailed: true);
        }

        public IFailureValue Lookup(IMistType receiver)
        {
            return PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, receiver), memberName, ctx, context);
        }

        public IFailureValue Error()
        {
            return new ErrorExpression(node);
        }

        public bool IsAccess(IFailureValue member)
        {
            return member is MemberAccessExpression;
        }

        public bool IsGroup(IFailureValue member)
        {
            return member is MethodGroupExpression;
        }

        public bool IsError(IFailureValue member)
        {
            return member is ErrorExpression;
        }

        public IFailureValue AttachAccess(IFailureValue member)
        {
            var access = (MemberAccessExpression)member;
            return new MemberAccessExpression(
                access.Node, access.Receiver, access.MemberName, access.Type, access.TypeArguments, access.IsConditional, access.Member, access.IsFailed)
            {
                Captures = Captures,
            };
        }

        public IFailureValue AttachGroup(IFailureValue member)
        {
            return ((MethodGroupExpression)member).ThroughClosing(Captures);
        }

        public void ReportOutsideBody(int index)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.SlotValueOutsideBody, node, null, new NameValue(Captures[index].Name));
        }

        public IFailureValue State(IFailureValue member)
        {
            var call = (GenericTypeMethodCallExpressionPrimaryNode)node;
            return StatedMethodArguments.Bind((Expression)member, call.MethodTypeArgs, memberName, node, ctx, context);
        }

        public IFailureValue Invoke(IFailureValue statedMember, bool pending)
        {
            var call = (GenericTypeMethodCallExpressionPrimaryNode)node;
            return PostfixBinder.BindInvocation(node, (Expression)statedMember, call.Arguments,
                (statedMember as MethodGroupExpression)?.StatedTypeArguments, ctx, context, captures: pending ? Captures : []);
        }
    }
}