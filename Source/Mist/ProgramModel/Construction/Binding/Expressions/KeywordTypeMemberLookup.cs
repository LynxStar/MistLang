using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class KeywordTypeMemberLookup
{
    public static (Expression Receiver, MemberResolution.MemberLookup Lookup)? Resolve(
        Expression receiver, string memberName, SyntaxNode node, BindingContext ctx, BuilderContext context)
    {
        if(receiver is not TypeLiteralExpression literal
            || KeywordMembers.Resolve(literal.Node, literal, literal.ReferencedType, new Steps(memberName, node, ctx.Scope, context)) is not { } member)
        {
            return null;
        }

        var answer = member.Answer;
        return ((Expression)member.Receiver,
            new MemberResolution.MemberLookup(answer.Found, (ConstructedType?)answer.Constructed, answer.IsReported));
    }

    private sealed class Steps(string memberName, SyntaxNode node, Scope scope, BuilderContext context) : IKeywordMemberSteps
    {
        public MemberAnswer Static(IMistType represented, bool reportMissing)
        {
            return Answer(represented, MemberVisibility.StaticOnly, reportMissing);
        }

        public MemberAnswer Instance(IMistType metatype)
        {
            return Answer(metatype, MemberVisibility.InstanceOnly, reportMissing: false);
        }

        public IFailureValue Named(SyntaxNode keyword, IMistType represented)
        {
            return new TypeReferenceExpression(keyword, represented);
        }

        private MemberAnswer Answer(IMistType subject, MemberVisibility visibility, bool reportMissing)
        {
            var (found, constructed, reported) = MemberResolution.Resolve(
                subject, memberName, visibility, node, context, scope, allowExtensionProperties: true, reportMissing);
            return new MemberAnswer(found, constructed, reported);
        }
    }
}