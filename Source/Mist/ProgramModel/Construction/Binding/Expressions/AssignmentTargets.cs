using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The syntax of the one access an assignment writes through: the last suffix of a bare postfix target,
/// or its primary where it has none. Anything else -- an operator chain, a range -- is not storage, and a
/// write check at any access inside it would complain about a program that is wrong for another reason.
/// </summary>
internal static class AssignmentTargets
{
    public static bool HasFailedType(Expression target)
    {
        return target switch
        {
            // A local can record a failed initializer while still having a usable declared type.
            LocalReferenceExpression { Local: var local } => local.TypeIsFailed || (local.Type is ErrorType && local.IsFailed),
            FieldReferenceExpression { Field.TypeIsFailed: true } => true,
            PropertyReferenceExpression { Property.TypeIsFailed: true } => true,
            BackingFieldReferenceExpression { Property.TypeIsFailed: true } => true,
            ExtensionPropertyAccessExpression { Property.TypeIsFailed: true } => true,
            IndexExpression { Indexer.TypeIsFailed: true } => true,
            ArrayCreationExpression { ElementTypeIsFailed: true } => true,
            ErrorExpression { FailedStorageType: not null } => true,
            MemberAccessExpression access => HasFailedMemberType(access.Member),
            _ => false,
        };
    }

    public static IMistType ContextualTypeOf(Expression target)
    {
        return target is ErrorExpression { FailedStorageType: { } storage } ? storage : target.Type;
    }

    public static bool HasFailedMemberType(LookupResult? member)
    {
        return member is FieldResult { Field.TypeIsFailed: true } or PropertyResult { Property.TypeIsFailed: true };
    }

    public static SyntaxNode? AccessNodeOf(VoidCoalescingNode target)
    {
        return BarePostfix(target) is { } postfix ? AccessNodeOf(postfix) : null;
    }

    internal static PostfixNode? BarePostfix(VoidCoalescingNode target)
    {
        return OperatorBinder.IsBare(target.LogicalOrs) ? BarePostfix(target.Left) : null;
    }

    internal static PostfixNode? BarePostfix(LogicalOrNode target)
    {
        return OperatorBinder.IsBare(target.LogicalAnds)
            && OperatorBinder.IsBare(target.Left.Equalitys)
            && target.Left.Left is { Group0.IsDefaultOrEmpty: true, Left: var operand }
            ? BarePostfix(operand)
            : null;
    }

    internal static PostfixNode? BarePostfix(RelationalNode target)
    {
        return target is RelationalComparisonRelationalNode { Group0.IsDefaultOrEmpty: true } comparison
            ? BarePostfix(comparison.Left) : null;
    }

    internal static PostfixNode? BarePostfix(BitwiseOrNode target)
    {
        return target.BitwiseXors.IsDefaultOrEmpty && target.Left.BitwiseAnds.IsDefaultOrEmpty
            && target.Left.Left.Shifts.IsDefaultOrEmpty && target.Left.Left.Left.Group0.IsDefaultOrEmpty
            && target.Left.Left.Left.Left is { Group0.IsDefaultOrEmpty: true, Left: { Group0.IsDefaultOrEmpty: true, Left: NonRangeRangeNode { Operand: PostfixExpressionUnaryNode { Primary: var postfix } } } }
            ? postfix : null;
    }

    public static SyntaxNode? AccessNodeOf(UnaryNode target)
    {
        return target is PostfixExpressionUnaryNode { Primary: var postfix } ? AccessNodeOf(postfix) : null;
    }

    public static SyntaxNode? AccessNodeOf(PostfixNode postfix)
    {
        return AccessNodeBefore(postfix, postfix.Suffix.Length);
    }

    /// <summary>
    /// How a postfix increment names its target from inside the chain it ends.
    /// </summary>
    public static SyntaxNode? AccessNodeBefore(PostfixNode postfix, int suffixIndex)
    {
        if(suffixIndex > 0)
        {
            return postfix.Suffix[suffixIndex - 1];
        }

        if(postfix.Target is ParenthesizedExpressionPrimaryNode { Inner: var inner })
        {
            return inner.AsAssignmentOrNull() is { Group0: null } bare ? AccessNodeOf(bare.Target) : null;
        }

        return postfix.Target;
    }
}