using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static class Callability
{
    public static MethodGroupExpression? ExtensionMethods(Expression callee, BindingContext ctx, BuilderContext context)
    {
        var site = new Callee(callee, ctx.Scope, context);
        return (MethodGroupExpression?)CallableValues.ExtensionGroup(site, site);
    }

    internal sealed class Callee(Expression value, Scope scope, BuilderContext context) : ICallee, ICalleeAccess, ICallabilityQueries
    {
        private readonly MemberAccessExpression? access = value as MemberAccessExpression;

        private TypeInterner Interner => context.ProgramModel.TypeInterner;

        public IFailureValue Value => value;

        public string? Name => value switch
        {
            MemberAccessExpression member => member.MemberName,
            LocalReferenceExpression local => local.Local.Name,
            FieldReferenceExpression stored => stored.Field.Name,
            PropertyReferenceExpression property => property.Property.Name,
            ExtensionPropertyAccessExpression extension => extension.Property.Name,
            _ => null,
        };

        public IMistType? NamedType => (value as TypeReferenceExpression)?.ReferencedType;

        public bool IsPlaceholder => value is UnresolvedExpression or NamespaceReferenceExpression;

        public bool IsReported => PriorFailure.Of(value);

        public ICalleeAccess? Access => access is null ? null : this;

        public IFailureValue Receiver => access!.Receiver;

        public IMistType? NamedReceiver => (access!.Receiver as TypeReferenceExpression)?.ReferencedType;

        public LookupResult? Member => access!.Member;

        public bool IsConditional => access!.IsConditional;

        public IMistType? PresentType => access!.PresentType;

        public IMistType Expand(IMistType subject)
        {
            return AliasTransparency.Expand(subject, Interner);
        }

        public IMistType Present(IMistType subject)
        {
            return OptionalLifting.NonVoidPortion(subject, Interner);
        }

        public IFunctionType? Shape(IMistType subject)
        {
            return DelegateShape.Of(subject);
        }

        public bool IsUnsettled(IMistType subject)
        {
            return subject is MethodGroupType or UnboundLambdaType;
        }

        public bool AnswersMembers(IMistType subject)
        {
            return MemberResolution.AnswersMembers(subject);
        }

        public IMistType TypeValue()
        {
            return context.Resolver.LookupWellKnown(WellKnownTypes.Type);
        }

        public ExtensionAnswer FindExtensions(IMistType receiver, bool isStatic)
        {
            var (found, constructed, _) = MemberResolution.ResolveExtensionMethods(
                receiver, access!.MemberName, Visibility(isStatic), context, scope);
            return new ExtensionAnswer(found, constructed);
        }

        public IReadOnlyList<IMethod>? Methods(LookupResult found)
        {
            return (found as MethodGroupResult)?.Methods;
        }

        public IFailureValue Group(ExtensionAnswer answer)
        {
            var group = (MethodGroupResult)answer.Found;
            return new MethodGroupExpression(
                access!.Node, access.Receiver, access.MemberName, group.Methods, (ConstructedType?)answer.Constructed, access.IsConditional)
            {
                Paths = group.Paths,
                LessSpecific = group.LessSpecific ?? [],
            };
        }

        public IReadOnlyList<string> Offering(IMistType receiver, string name, bool isStatic)
        {
            return ExtensionLookup.NamespacesOffering(receiver, name, Visibility(isStatic), context.ProgramModel);
        }

        private static MemberVisibility Visibility(bool isStatic)
        {
            return isStatic ? MemberVisibility.StaticOnly : MemberVisibility.InstanceOnly;
        }
    }
}