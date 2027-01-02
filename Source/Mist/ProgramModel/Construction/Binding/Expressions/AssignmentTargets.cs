using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal static class AssignmentTargets
{
    public static bool HasFailedType(Expression target)
    {
        return WriteTargets.HasFailedType(target, AssignmentTargetFacts.Instance);
    }

    public static IMistType ContextualTypeOf(Expression target)
    {
        return WriteTargets.ContextualType(target, AssignmentTargetFacts.Instance);
    }

    public static bool HasFailedMemberType(LookupResult? member)
    {
        return WriteTargets.HasFailedMemberType(member, AssignmentTargetFacts.Instance);
    }

    public static SyntaxNode? AccessNodeOf(VoidCoalescingNode target)
    {
        return (SyntaxNode?)WriteTargets.Access(target, AssignmentSyntaxFacts.Instance);
    }

    internal static PostfixNode? BarePostfix(VoidCoalescingNode target)
    {
        return (PostfixNode?)WriteTargets.BarePostfix(target, AssignmentSyntaxFacts.Instance);
    }

    internal static PostfixNode? BarePostfix(LogicalOrNode target)
    {
        return (PostfixNode?)WriteTargets.BarePostfix(target, AssignmentSyntaxFacts.Instance);
    }

    internal static PostfixNode? BarePostfix(RelationalNode target)
    {
        return (PostfixNode?)WriteTargets.BarePostfix(target, AssignmentSyntaxFacts.Instance);
    }

    internal static PostfixNode? BarePostfix(BitwiseOrNode target)
    {
        return (PostfixNode?)WriteTargets.BarePostfix(target, AssignmentSyntaxFacts.Instance);
    }

    public static SyntaxNode? AccessNodeOf(UnaryNode target)
    {
        return (SyntaxNode?)WriteTargets.Access(target, AssignmentSyntaxFacts.Instance);
    }

    public static SyntaxNode? AccessNodeOf(PostfixNode postfix)
    {
        return (SyntaxNode?)WriteTargets.Access(postfix, AssignmentSyntaxFacts.Instance);
    }

    public static SyntaxNode? AccessNodeBefore(PostfixNode postfix, int suffixIndex)
    {
        return (SyntaxNode?)WriteTargets.Before(postfix, suffixIndex, AssignmentSyntaxFacts.Instance);
    }
}