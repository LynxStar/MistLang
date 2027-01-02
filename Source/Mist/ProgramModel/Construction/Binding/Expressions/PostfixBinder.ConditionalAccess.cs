using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static partial class PostfixBinder
{
    private static MemberAnswer InstanceMember(
        IMistType owner, string name, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        var (found, constructed, reported) = MemberResolution.Resolve(
            owner, name, MemberVisibility.InstanceOnly, node, context, ctx.Scope);
        return new MemberAnswer(found, constructed, reported);
    }

    private sealed class TaskDropSteps(SyntaxNode node, BindingContext ctx, BuilderContext context) : ITaskDropSteps
    {
        public IMistType? Target => ctx.TargetType;

        public bool IsAsync => ctx.IsAsyncContext;

        public bool IsOutsideBody => ctx.IsOutsideBody;

        public bool IsInLambda => ctx.InLambda;

        public bool IsConditionalCall(IFailureValue invocation)
        {
            return ((InvocationExpression)invocation).Receiver is MemberAccessExpression { IsConditional: true };
        }

        public IMistType? OptionalInner(IMistType subject)
        {
            return OptionalUnion.InnerType(subject);
        }

        public MemberAnswer Resolve(IMistType owner, string name)
        {
            return InstanceMember(owner, name, node, ctx, context);
        }

        public bool HasMethods(LookupResult found)
        {
            return found is MethodGroupResult { Methods.Count: > 0 };
        }

        public IFailureValue Missing()
        {
            return new ErrorExpression(node);
        }

        public IFailureValue Call(IFailureValue held, string name, MemberAnswer answer, IMistType? present, bool isImplicit)
        {
            var group = (MethodGroupResult)answer.Found;
            var callee = new MethodGroupExpression(
                node, (Expression)held, name, group.Methods, (ConstructedType?)answer.Constructed, isConditional: present is not null)
            {
                Paths = group.Paths,
                BoundReceiverType = present,
            };

            return BindInvocation(node, callee, arguments: null, typeArguments: null, ctx, context, isImplicit);
        }
    }

    private sealed class ConditionalAccessSteps(SyntaxNode node, BindingContext ctx, BuilderContext context)
        : HiddenMemberSteps(StorageAccess.Read, node, context), IConditionalAccessSteps
    {
        public IMistType Error => ErrorType.Instance;

        public bool Admits(IMistType subject)
        {
            return OptionalUnion.AdmitsConditionalAccess(subject);
        }

        public bool IsImplicitCall(IFailureValue receiver)
        {
            return receiver is InvocationExpression { IsImplicit: true };
        }

        public IFailureValue? Dropped(IFailureValue receiver)
        {
            return TaskResult.Dropped((Expression)receiver);
        }

        public IMistType NonVoid(IMistType subject)
        {
            return OptionalLifting.NonVoidPortion(subject, Context.ProgramModel.TypeInterner);
        }

        public MemberAnswer Resolve(IMistType owner, string name)
        {
            return InstanceMember(owner, name, Node, ctx, Context);
        }

        public bool HasMethods(LookupResult found)
        {
            return found is MethodGroupResult { Methods.Count: > 0 };
        }

        public IFailureValue Group(IFailureValue receiver, string name, MemberAnswer answer, IMistType owner)
        {
            var group = (MethodGroupResult)answer.Found;
            return new MethodGroupExpression(
                Node, (Expression)receiver, name, group.Methods, (ConstructedType?)answer.Constructed, isConditional: true)
            {
                Paths = group.Paths,
                LessSpecific = group.LessSpecific ?? [],
                BoundReceiverType = owner,
                CallerConditions = AccessSite.Conditions(ctx.Scope),
            };
        }

        public IClosingSubstitution Close(MemberAnswer answer, IMistType owner)
        {
            return TypeSubstitution.ForMember(
                (ConstructedType?)answer.Constructed, answer.Found, Context.ProgramModel.TypeInterner, owner);
        }

        public void RecordStorage(LookupResult found, IClosingSubstitution closing)
        {
            Context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(
                found, (TypeSubstitution)closing, Node, ctx.Scope);
        }

        public IMistType MemberType(MemberAnswer answer, IMistType owner, IClosingSubstitution closing)
        {
            return ((TypeSubstitution)closing).Apply(
                MemberTypeOf(answer.Found, (ConstructedType?)answer.Constructed, owner), Context.ProgramModel.TypeInterner);
        }

        public IMistType Lift(IMistType subject)
        {
            return OptionalLifting.Lift(
                subject, Context.Resolver.LookupWellKnown(WellKnownTypes.Void), Context.ProgramModel.TypeInterner);
        }

        public string StorageName(LookupResult found, string written)
        {
            return MemberResolution.StorageName(found, written);
        }

        public IFailureValue Access(IFailureValue receiver, ConditionalMember member)
        {
            return new MemberAccessExpression(
                Node, (Expression)receiver, member.Name, member.Type, isConditional: true, member: member.Found, isFailed: member.IsFailed)
            {
                BoundReceiverType = member.BoundReceiver,
                PresentType = member.Present,
            };
        }
    }
}