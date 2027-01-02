using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class AssignmentTargetFacts : IAssignmentTargetFacts
{
    public static readonly AssignmentTargetFacts Instance = new();

    public AssignmentValueKind Kind(IFailureValue value)
    {
        return value switch
        {
            LocalReferenceExpression => AssignmentValueKind.Local,
            FieldReferenceExpression => AssignmentValueKind.Field,
            PropertyReferenceExpression => AssignmentValueKind.Property,
            BackingFieldReferenceExpression => AssignmentValueKind.BackingField,
            ExtensionPropertyAccessExpression => AssignmentValueKind.ExtensionProperty,
            IndexExpression => AssignmentValueKind.Index,
            ArrayCreationExpression => AssignmentValueKind.Array,
            ErrorExpression => AssignmentValueKind.Error,
            MemberAccessExpression => AssignmentValueKind.Member,
            _ => AssignmentValueKind.Other,
        };
    }

    public bool DeclaredTypeFailed(IFailureValue value)
    {
        return value switch
        {
            LocalReferenceExpression n => n.Local.TypeIsFailed,
            FieldReferenceExpression n => n.Field.TypeIsFailed,
            PropertyReferenceExpression n => n.Property.TypeIsFailed,
            BackingFieldReferenceExpression n => n.Property.TypeIsFailed,
            ExtensionPropertyAccessExpression n => n.Property.TypeIsFailed,
            IndexExpression n => n.Indexer?.TypeIsFailed == true,
            ArrayCreationExpression n => n.ElementTypeIsFailed,
            _ => false,
        };
    }

    public bool InitializerFailed(IFailureValue value)
    {
        return ((LocalReferenceExpression)value).Local.IsFailed;
    }

    public bool IsError(IMistType type)
    {
        return type is ErrorType;
    }

    public IMistType? FailedStorageType(IFailureValue value)
    {
        return ((ErrorExpression)value).FailedStorageType;
    }

    public LookupResult? Member(IFailureValue value)
    {
        return ((MemberAccessExpression)value).Member;
    }

    public bool FieldTypeFailed(IField field)
    {
        return ((Field)field).TypeIsFailed;
    }

    public bool PropertyTypeFailed(IProperty property)
    {
        return ((Property)property).TypeIsFailed;
    }
}