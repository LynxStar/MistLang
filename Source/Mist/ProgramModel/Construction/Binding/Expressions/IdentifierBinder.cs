using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// Only the constructed receiver knows which projections its open pack supplies. The scope chain gets
/// first choice so a projection cannot hide a local or another name that already resolves.
/// </summary>
internal static class IdentifierBinder
{
    internal static Expression BindIdentifier(IdentifierExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return BindName(node, node.Name.Lexeme, ctx, context);
    }

    internal static Expression BindName(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context)
    {
        // An expression position admits every kind of member, so the request starts wide; the
        // scopes narrow it themselves on the way out of a static member or a nested type.
        var result = ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node, context.Diagnostics));

        if(result is NotFoundResult && name.Length > 0 && char.IsAsciiDigit(name[^1])
            && ctx.Scope.Lookup(LookupRequest.Receiver(node)) is ReceiverResult { Type: MemberType owner })
        {
            var self = SelfConstruction.Of(owner, context.ProgramModel.TypeInterner);
            if(SpreadProjection.Find(self as ConstructedType, owner, name, context) is not null)
            {
                var receiver = new ThisExpression(node, self) { DeclaredTier = ctx.EnclosingMethod?.DeclaredThisTier };
                return PostfixBinder.BindMemberAccess(node, receiver, name, ctx, context);
            }
        }

        if(IsWrittenThrough(result, ctx))
        {
            return BindEnclosing(node, name, result, ctx, context);
        }

        if(result is TypeResult named)
        {
            if(context.Resolver.RefuseOpenAttributeSlot(named, ctx.Scope, node, name))
            {
                return new ErrorExpression(node);
            }

            context.ProgramModel.TypeNamings.Record(named.Type, ctx.Scope, node);
        }

        if(result is FieldResult or PropertyResult)
        {
            var closing = TypeSubstitution.ForMember(null, result, context.ProgramModel.TypeInterner);
            if(context.Resolver.RefuseOpenAttributeProjection(result, closing, ctx.Scope, node))
            {
                return new ErrorExpression(node);
            }

            context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(result, closing, node, ctx.Scope);
        }

        return result switch
        {
            VariableResult variable => new LocalReferenceExpression(node, variable.Variable, BodyScope.NarrowedIn(ctx.Scope, variable.Variable)),
            FieldResult field => new FieldReferenceExpression(node, field.Field, Reached(field.Field.Type, field.BaseConstructions, ctx.Scope, context))
            {
                ImplicitReceiver = AccessSite.Of(ctx.Scope).Owner,
            },
            PropertyResult property => new PropertyReferenceExpression(
                node, property.Property, Reached(property.Property.Type, property.BaseConstructions, ctx.Scope, context))
            {
                BaseConstructions = property.BaseConstructions,
                ImplicitReceiver = AccessSite.Of(ctx.Scope).Owner,
            },
            TypeResult { IsFailed: true } or TypeResult { Type: TypeAlias { IsFailed: true } } => new ErrorExpression(node),
            TypeResult { Slot: { } slot } closed => new TypeReferenceExpression(node, context.ProgramModel.TypeInterner.ReadOf(slot, closed.Type)),
            TypeResult type => new TypeReferenceExpression(node, context.Resolver.CloseNamed(type, ctx.Scope, name, node)),
            MethodGroupResult { Methods.Count: > 0 } group => new MethodGroupExpression(node, null, name, group.Methods, null)
            {
                Paths = group.Paths,
                EnclosingType = AccessSite.Of(ctx.Scope).Owner,
                CallerConditions = AccessSite.Conditions(ctx.Scope),
            },
            NamespaceResult ns => new NamespaceReferenceExpression(node, ns.NamespaceName),
            AmbiguousResult ambiguous => ReportAmbiguous(node, name, ambiguous, context),

            // Not folded into the fallthrough, which covers results the binder cannot represent yet,
            // such as a bare enum variant: those are the compiler being unfinished and stay silent;
            // this one is the program being wrong.
            NotFoundResult => ReportUnresolved(node, name, ctx, context),

            _ => new UnresolvedExpression(node),
        };
    }

    internal static MethodGroupExpression? BindGroup(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context)
    {
        var found = ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node, context.Diagnostics));

        return found is not MethodGroupResult { Methods.Count: > 0 } group ? null
            : IsWrittenThrough(group, ctx) ? BindEnclosing(node, name, group, ctx, context) as MethodGroupExpression
            : new MethodGroupExpression(node, null, name, group.Methods, null)
            {
                Paths = group.Paths,
                EnclosingType = AccessSite.Of(ctx.Scope).Owner,
                CallerConditions = AccessSite.Conditions(ctx.Scope),
            };
    }

    /// <summary>
    /// A newtype declared inside the type that answers can still write the bare name in its own members, but a
    /// conversion spells every static through a type, and the bare name does not say which closing of it that is.
    /// </summary>
    private static bool IsWrittenThrough(LookupResult found, BindingContext ctx)
    {
        return found.Encloser is not null && (!found.IsWithinEncloser || ConversionScope.Around(ctx.Scope) is not null);
    }

    private static Expression BindEnclosing(Storm.Runtime.SyntaxNode node, string name, LookupResult found, BindingContext ctx, BuilderContext context)
    {
        var path = found switch
        {
            FieldResult field => field.BaseConstructions,
            PropertyResult property => property.BaseConstructions,
            MethodGroupResult group => group.Paths?.Values.FirstOrDefault(),
            _ => null,
        };
        var interner = context.ProgramModel.TypeInterner;
        var encloser = TypeSubstitution.ForPath(receiver: null, path, interner).Apply(found.Encloser!, interner);

        var access = PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, encloser), name, ctx, context);

        return access switch
        {
            MemberAccessExpression { IsFailed: false, Member: FieldResult { Field: var field } } through
                => new FieldReferenceExpression(node, field, through.Type) { Through = through },
            MemberAccessExpression { IsFailed: false, Member: PropertyResult { Property: var property } } through
                => new PropertyReferenceExpression(node, property, through.Type) { Through = through },
            _ => access,
        };
    }

    private static IMistType? Reached(IMistType declared, IReadOnlyList<ConstructedType> path, Scope scope, BuilderContext context)
    {
        var interner = context.ProgramModel.TypeInterner;
        var reached = path.Count == 0 ? null : TypeSubstitution.ForPath(receiver: null, path, interner).Apply(declared, interner);
        return AccessSite.Conditions(scope).FirstOrDefault(condition => condition.IsCopied) is { EnclosingParameter: { } slot } copied
            && TypeSubstitution.ForParameters([slot], [copied]).Apply(reached ?? declared, interner) is var seen && !ReferenceEquals(seen, declared) ? seen : reached;
    }

    private static Expression ReportUnresolved(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context)
    {
        ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.UnresolvedIdentifier, node,
            ProjectedWithholding.Frames(ctx.Scope, name), new NameValue(name));

        // ErrorExpression, not UnresolvedExpression: the name will not resolve on a later pass, and
        // the emitter must not report a second time for the same cause.
        return new ErrorExpression(node);
    }

    private static Expression ReportAmbiguous(
        Storm.Runtime.SyntaxNode node, string name, AmbiguousResult ambiguous, BuilderContext context)
    {
        context.Diagnostics.ReportAtNodeTyped(
            ProgramModelDiagnostics.AmbiguousIdentifier, node, null, new NameValue(name), MemberResolution.Describe(ambiguous));

        return new ErrorExpression(node);
    }
}