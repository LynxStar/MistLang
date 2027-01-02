using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class IdentifierBinder
{
    internal static Expression BindIdentifier(IdentifierExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        return BindName(node, node.Name.Lexeme, ctx, context);
    }

    internal static Expression BindName(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context)
    {
        return (Expression)IdentifierExpressions.Bind(name, new Site(node, name, ctx, context));
    }

    internal static MethodGroupExpression? BindGroup(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context)
    {
        return IdentifierExpressions.Group(new Site(node, name, ctx, context)) as MethodGroupExpression;
    }

    private sealed class Site(Storm.Runtime.SyntaxNode node, string name, BindingContext ctx, BuilderContext context) : IIdentifierSteps
    {
        private TypeInterner Interner => context.ProgramModel.TypeInterner;

        public LookupResult Lookup()
        {
            return ctx.Scope.Lookup(new LookupRequest(name, MemberVisibility.InstanceAndStatic, node, context.Diagnostics));
        }

        public IMistType? ReceiverOwner()
        {
            return (ctx.Scope.Lookup(LookupRequest.Receiver(node)) as ReceiverResult)?.Type as MemberType;
        }

        public IMistType Self(IMistType owner)
        {
            return SelfConstruction.Of((MemberType)owner, Interner);
        }

        public bool HasProjection(IMistType self, IMistType owner)
        {
            return SpreadProjection.Find(self as ConstructedType, (MemberType)owner, name, context) is not null;
        }

        public IFailureValue Project(IMistType self)
        {
            var receiver = new ThisExpression(node, self) { DeclaredTier = ctx.EnclosingMethod?.DeclaredThisTier };
            return PostfixBinder.BindMemberAccess(node, receiver, name, ctx, context);
        }

        public bool InConversion()
        {
            return ConversionScope.Around(ctx.Scope) is not null;
        }

        public IEnumerable<IReadOnlyList<IConstructedType>> MethodPaths(LookupResult found)
        {
            return (found as MethodGroupResult)?.Paths?.Values ?? [];
        }

        public IMistType ApplyPath(IMistType declared, IReadOnlyList<IConstructedType>? path)
        {
            var bases = path is null ? null : path as IReadOnlyList<ConstructedType> ?? [.. path.Cast<ConstructedType>()];
            return TypeSubstitution.ForPath(null, bases, Interner).Apply(declared, Interner);
        }

        public IReadOnlyList<ITypeParameter> Conditions()
        {
            return AccessSite.Conditions(ctx.Scope);
        }

        public bool IsCopied(ITypeParameter condition)
        {
            return ((TypeParameter)condition).IsCopied;
        }

        public ITypeParameter? EnclosingParameter(ITypeParameter condition)
        {
            return ((TypeParameter)condition).EnclosingParameter;
        }

        public IMistType ApplyCopy(IMistType subject, ITypeParameter slot, ITypeParameter copy)
        {
            return TypeSubstitution.ForParameters([(TypeParameter)slot], [copy]).Apply(subject, Interner);
        }

        public IFailureValue Access(IMistType owner)
        {
            return PostfixBinder.BindMemberAccess(node, new TypeReferenceExpression(node, owner), name, ctx, context);
        }

        public bool AccessFailed(IFailureValue access)
        {
            return access is MemberAccessExpression { IsFailed: true };
        }

        public LookupResult? AccessMember(IFailureValue access)
        {
            return (access as MemberAccessExpression)?.Member;
        }

        public IFailureValue ThroughField(FieldResult held, IFailureValue access)
        {
            return new FieldReferenceExpression(node, held.Field, access.Type) { Through = (MemberAccessExpression)access };
        }

        public IFailureValue ThroughProperty(PropertyResult prop, IFailureValue access)
        {
            return new PropertyReferenceExpression(node, prop.Property, access.Type) { Through = (MemberAccessExpression)access };
        }

        public bool IsVariable(LookupResult found)
        {
            return found is VariableResult;
        }

        public IFailureValue Local(LookupResult found)
        {
            var variable = ((VariableResult)found).Variable;
            return new LocalReferenceExpression(node, variable, BodyScope.NarrowedIn(ctx.Scope, variable));
        }

        public bool RefuseSlot(TypeResult named)
        {
            return context.Resolver.RefuseOpenAttributeSlot(named, ctx.Scope, node, name);
        }

        public void RecordName(IMistType named)
        {
            context.ProgramModel.TypeNamings.Record(named, ctx.Scope, node);
        }

        public bool FailedAlias(IMistType named)
        {
            return named is TypeAlias { IsFailed: true };
        }

        public IMistType Read(ITypeParameter slot, IMistType declared)
        {
            return Interner.ReadOf((TypeParameter)slot, declared);
        }

        public IMistType Close(TypeResult named)
        {
            return context.Resolver.CloseNamed(named, ctx.Scope, name, node);
        }

        public IFailureValue TypeReference(IMistType named)
        {
            return new TypeReferenceExpression(node, named);
        }

        public IClosingSubstitution StorageClosing(LookupResult found)
        {
            return TypeSubstitution.ForMember(null, found, Interner);
        }

        public bool RefuseProjection(LookupResult found, IClosingSubstitution closing)
        {
            return context.Resolver.RefuseOpenAttributeProjection(found, (TypeSubstitution)closing, ctx.Scope, node);
        }

        public void RecordStorage(LookupResult found, IClosingSubstitution closing)
        {
            context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(found, (TypeSubstitution)closing, node, ctx.Scope);
        }

        public IFailureValue FieldRead(FieldResult held, IMistType? reached)
        {
            return new FieldReferenceExpression(node, held.Field, reached) { ImplicitReceiver = AccessSite.Of(ctx.Scope).Owner };
        }

        public IFailureValue PropertyRead(PropertyResult prop, IMistType? reached)
        {
            return new PropertyReferenceExpression(node, prop.Property, reached)
            {
                BaseConstructions = prop.BaseConstructions,
                ImplicitReceiver = AccessSite.Of(ctx.Scope).Owner,
            };
        }

        public int MethodCount(LookupResult found)
        {
            return (found as MethodGroupResult)?.Methods.Count ?? 0;
        }

        public IFailureValue Methods(LookupResult found)
        {
            var group = (MethodGroupResult)found;
            return new MethodGroupExpression(node, null, name, group.Methods, null)
            {
                Paths = group.Paths,
                EnclosingType = AccessSite.Of(ctx.Scope).Owner,
                CallerConditions = AccessSite.Conditions(ctx.Scope),
            };
        }

        public string? NamespaceName(LookupResult found)
        {
            return (found as NamespaceResult)?.NamespaceName;
        }

        public IFailureValue NamespaceReference(string prefix)
        {
            return new NamespaceReferenceExpression(node, prefix);
        }

        public void ReportAmbiguous(AmbiguousResult ambiguous)
        {
            context.Diagnostics.ReportAtNodeTyped(
                ProgramModelDiagnostics.AmbiguousIdentifier, node, null, new NameValue(name), MemberResolution.Describe(ambiguous));
        }

        public void ReportUnresolved()
        {
            ProjectedWithholding.Report(context.Diagnostics, ProgramModelDiagnostics.UnresolvedIdentifier, node,
                ProjectedWithholding.Frames(ctx.Scope, name), new NameValue(name));
        }

        public IFailureValue Error()
        {
            return new ErrorExpression(node);
        }

        public IFailureValue Unresolved()
        {
            return new UnresolvedExpression(node);
        }
    }
}