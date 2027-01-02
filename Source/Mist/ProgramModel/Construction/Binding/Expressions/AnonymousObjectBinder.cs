using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// A PROJECTED member takes its name from the syntax it was written as, never from what that syntax
/// resolved to, since a bound expression that is not a member access has no name to read. So the name
/// is decided before the value is bound, which also lets an unnameable projection be refused without
/// binding anything.
/// </summary>
internal static class AnonymousObjectBinder
{
    internal static Expression Bind(
        AnonymousTypeExpressionPrimaryNode node, BindingContext ctx, BuilderContext context)
    {
        var steps = new MemberSteps(ctx, context);
        if(AnonymousMembers.Bind(node.Properties, steps) is not { } members)
        {
            return new ErrorExpression(node);
        }

        if(members.HasRepeat)
        {
            return new ErrorExpression(node, steps.Values);
        }

        return new AnonymousObjectExpression(
            node, steps.Values, context.ProgramModel.TypeInterner.GetOrCreateAnonymousType(members.Names, members.Types));
    }

    private sealed class MemberSteps(BindingContext ctx, BuilderContext context) : IAnonymousMemberSteps
    {
        public List<Expression> Values { get; } = [];

        public void RefuseProjection(PostfixNode projection)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.AnonymousMemberNotNameable, projection, null);
        }

        public void RefuseRepeat(AnonymousPropertyNode member, string name)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.DuplicateAnonymousMember, member, null, new NameValue(name));
        }

        public IMistType BindUntargeted(ExpressionNode value)
        {
            using(ctx.PushTargetType(null))
            {
                return Keep(ExpressionBinder.BindExpression(value, ctx, context));
            }
        }

        public IMistType BindUntargeted(PostfixNode projection)
        {
            using(ctx.PushTargetType(null))
            {
                return Keep(PostfixBinder.BindPostfix(projection, ctx, context));
            }
        }

        private IMistType Keep(Expression value)
        {
            Values.Add(value);
            return value.Type;
        }
    }
}