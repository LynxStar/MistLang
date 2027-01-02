using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal enum AssignmentSyntaxKind
{
    Other, VoidCoalescing, LogicalOr, LogicalAnd, Equality, Comparison, BitwiseOr,
    BitwiseXor, BitwiseAnd, Shift, Additive, Multiplicative, NonRange, PostfixUnary,
    Postfix, Parenthesized, AssignmentExpression, Assignment,
}

internal interface IAssignmentSyntaxFacts
{
    AssignmentSyntaxKind Kind(object node);
    int TailCount(object node);
    object Left(object node);
    object Suffix(object node, int index);
}

internal enum AssignmentValueKind
{
    Other, Local, Field, Property, BackingField, ExtensionProperty, Index, Array, Error, Member,
}

internal interface IAssignmentTargetFacts
{
    AssignmentValueKind Kind(IFailureValue value);
    bool DeclaredTypeFailed(IFailureValue value);
    bool InitializerFailed(IFailureValue value);
    bool IsError(IMistType entity);
    IMistType? FailedStorageType(IFailureValue value);
    LookupResult? Member(IFailureValue value);
    bool FieldTypeFailed(IField declaredField);
    bool PropertyTypeFailed(IProperty property);
}

internal static class WriteTargets
{
    public static bool HasFailedType(IFailureValue value, IAssignmentTargetFacts facts)
    {
        var kind = facts.Kind(value);
        if(kind == AssignmentValueKind.Local)
        {
            return facts.DeclaredTypeFailed(value) || (facts.IsError(value.Type) && facts.InitializerFailed(value));
        }

        if(kind is AssignmentValueKind.Field or AssignmentValueKind.Property
            or AssignmentValueKind.BackingField or AssignmentValueKind.ExtensionProperty
            or AssignmentValueKind.Index or AssignmentValueKind.Array)
        {
            return facts.DeclaredTypeFailed(value);
        }

        if(kind == AssignmentValueKind.Error)
        {
            return facts.FailedStorageType(value) is not null;
        }

        return kind == AssignmentValueKind.Member && HasFailedMemberType(facts.Member(value), facts);
    }

    public static IMistType ContextualType(IFailureValue value, IAssignmentTargetFacts facts)
    {
        if(facts.Kind(value) == AssignmentValueKind.Error && facts.FailedStorageType(value) is IMistType storage)
        {
            return storage;
        }

        return value.Type;
    }

    public static bool HasFailedMemberType(LookupResult? member, IAssignmentTargetFacts facts)
    {
        if(member is FieldResult declaredField)
        {
            return facts.FieldTypeFailed(declaredField.Declared);
        }

        return member is PropertyResult property && facts.PropertyTypeFailed(property.Declared);
    }

    public static object? BarePostfix(object node, IAssignmentSyntaxFacts facts)
    {
        var current = node;
        while(true)
        {
            var kind = facts.Kind(current);
            if(kind == AssignmentSyntaxKind.Postfix)
            {
                return current;
            }

            if(kind is AssignmentSyntaxKind.VoidCoalescing or AssignmentSyntaxKind.LogicalOr
                or AssignmentSyntaxKind.LogicalAnd or AssignmentSyntaxKind.Equality
                or AssignmentSyntaxKind.Comparison or AssignmentSyntaxKind.BitwiseOr
                or AssignmentSyntaxKind.BitwiseXor or AssignmentSyntaxKind.BitwiseAnd
                or AssignmentSyntaxKind.Shift or AssignmentSyntaxKind.Additive
                or AssignmentSyntaxKind.Multiplicative)
            {
                if(facts.TailCount(current) != 0)
                {
                    return null;
                }
            }
            else if(kind is not AssignmentSyntaxKind.NonRange and not AssignmentSyntaxKind.PostfixUnary)
            {
                return null;
            }

            current = facts.Left(current);
        }
    }

    public static object? Access(object node, IAssignmentSyntaxFacts facts)
    {
        var postfix = BarePostfix(node, facts);
        if(postfix is not null)
        {
            return Before(postfix, facts.TailCount(postfix), facts);
        }

        return null;
    }

    public static object? Before(object postfix, int suffixIndex, IAssignmentSyntaxFacts facts)
    {
        if(suffixIndex > 0)
        {
            return facts.Suffix(postfix, suffixIndex - 1);
        }

        var target = facts.Left(postfix);
        if(facts.Kind(target) == AssignmentSyntaxKind.Parenthesized)
        {
            var inner = facts.Left(target);
            if(facts.Kind(inner) != AssignmentSyntaxKind.AssignmentExpression)
            {
                return null;
            }

            var assignment = facts.Left(inner);
            if(facts.TailCount(assignment) == 0)
            {
                return Access(facts.Left(assignment), facts);
            }

            return null;
        }

        return target;
    }
}