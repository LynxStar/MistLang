using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramModel.Construction.Binding.StorageWrites;

internal sealed class StorageNodes : IStorageNodes
{
    public static readonly StorageNodes Instance = new();

    public IEqualityComparer<IFailureValue> ValueIdentity => ReferenceEqualityComparer.Instance;

    public StorageNodeKind Kind(object node)
    {
        return node switch
        {
            MemberAccessExpression => StorageNodeKind.MemberAccess,
            InvocationExpression => StorageNodeKind.Invocation,
            FieldReferenceExpression => StorageNodeKind.FieldReference,
            BackingFieldReferenceExpression => StorageNodeKind.BackingFieldReference,
            PropertyReferenceExpression => StorageNodeKind.PropertyReference,
            ExtensionPropertyAccessExpression => StorageNodeKind.ExtensionProperty,
            IndexExpression => StorageNodeKind.Index,
            TypeReferenceExpression => StorageNodeKind.TypeReference,
            AssignmentExpression => StorageNodeKind.Assignment,
            CompoundAssignmentExpression => StorageNodeKind.CompoundAssignment,
            SpreadExpression => StorageNodeKind.Spread,
            NewExpression => StorageNodeKind.Creation,
            DefaultExpression => StorageNodeKind.Default,
            BinaryExpression => StorageNodeKind.Binary,
            UnaryExpression => StorageNodeKind.Unary,
            ImplicitConversionExpression => StorageNodeKind.ImplicitConversion,
            CastExpression => StorageNodeKind.Cast,
            ForEachStatement => StorageNodeKind.ForEach,
            _ => StorageNodeKind.Other,
        };
    }

    public IFailureValue Target(IFailureValue assignment)
    {
        return assignment is CompoundAssignmentExpression compound ? compound.Target : ((AssignmentExpression)assignment).Target;
    }

    public IFailureValue Value(IFailureValue assignment)
    {
        return assignment is CompoundAssignmentExpression compound ? compound.Value : ((AssignmentExpression)assignment).Value;
    }

    public bool IsCoalescing(IFailureValue assignment)
    {
        return ((AssignmentExpression)assignment).IsCoalescing;
    }

    public IMethod? Applied(IFailureValue operation)
    {
        return operation switch
        {
            CompoundAssignmentExpression compound => compound.Operator,
            BinaryExpression binary => binary.Operator,
            UnaryExpression unary => unary.Operator,
            ImplicitConversionExpression conversion => conversion.Operator,
            CastExpression cast => cast.Operator,
            _ => null,
        };
    }

    public IFailureValue Left(IFailureValue binary)
    {
        return ((BinaryExpression)binary).Left;
    }

    public IFailureValue Right(IFailureValue binary)
    {
        return ((BinaryExpression)binary).Right;
    }

    public IFailureValue Operand(IFailureValue operation)
    {
        return operation switch
        {
            SpreadExpression spread => spread.Operand,
            UnaryExpression unary => unary.Operand,
            ImplicitConversionExpression conversion => conversion.Operand,
            _ => ((CastExpression)operation).Operand,
        };
    }

    public IMistType TargetType(IFailureValue conversion)
    {
        return conversion is CastExpression cast ? cast.TargetType : ((ImplicitConversionExpression)conversion).TargetType;
    }

    public IFailureValue Receiver(IFailureValue access)
    {
        return access switch
        {
            MemberAccessExpression member => member.Receiver,
            IndexExpression index => index.Receiver,
            _ => ((ExtensionPropertyAccessExpression)access).Receiver,
        };
    }

    public LookupResult? Member(IFailureValue access)
    {
        return ((MemberAccessExpression)access).Member;
    }

    public bool IsConditional(IFailureValue access)
    {
        return ((MemberAccessExpression)access).IsConditional;
    }

    public IMistType ReferencedType(IFailureValue reference)
    {
        return ((TypeReferenceExpression)reference).ReferencedType;
    }

    public IProperty Property(IFailureValue access)
    {
        return access is PropertyReferenceExpression reference ? reference.Property : ((ExtensionPropertyAccessExpression)access).Property;
    }

    public IReadOnlyList<IConstructedType> Path(IFailureValue reference)
    {
        return ((PropertyReferenceExpression)reference).BaseConstructions;
    }

    public IIndexer? Indexer(IFailureValue access)
    {
        return ((IndexExpression)access).Indexer;
    }

    public IReadOnlyList<IFailureValue> Arguments(IFailureValue access)
    {
        return ((IndexExpression)access).Arguments;
    }
}

internal sealed class StorageClosings(ProgramModelClass model) : IStorageClosings
{
    private readonly TypeInterner interner = model.TypeInterner;

    public IEqualityComparer<IProperty> PropertyIdentity => ReferenceEqualityComparer.Instance;

    public IClosingSubstitution Empty => TypeSubstitution.Empty;

    public IMistType Unwrap(IMistType written)
    {
        return Ancestry.Unwrap(written);
    }

    public IMistType NonVoidPortion(IMistType written)
    {
        return OptionalLifting.NonVoidPortion(written, interner);
    }

    public bool IsDeclaredByType(IProperty property)
    {
        return ((Property)property).DeclaringType is not null;
    }

    public IMemberType? DeclaringType(IIndexer indexer)
    {
        return ((Indexer)indexer).DeclaringType;
    }

    public IEnumerable<IExtensionBlock> Blocks()
    {
        return model.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions);
    }

    public IMistType? ReceiverShape(IExtensionBlock block)
    {
        return ((ExtensionBlock)block).ResolvedReceiverType;
    }

    public IReadOnlyList<IMistType>? Unify(IExtensionBlock block, IMistType declared, IMistType receiver)
    {
        return TypeArgumentInference.Unify(declared, receiver, ((ExtensionBlock)block).TypeParametersList, interner.Emitted);
    }

    public IClosingSubstitution ForParameters(IExtensionBlock block, IReadOnlyList<IMistType> arguments)
    {
        return TypeSubstitution.ForParameters(((ExtensionBlock)block).TypeParametersList, arguments);
    }

    public IClosingSubstitution ForPath(IConstructedType? receiver, IReadOnlyList<IConstructedType> path)
    {
        return TypeSubstitution.ForPath((ConstructedType?)receiver, path as IReadOnlyList<ConstructedType> ?? [.. path.Cast<ConstructedType>()], interner);
    }

    public IClosingSubstitution? Inherited(IMistType receiver, IMemberType declaring)
    {
        return Ancestry.SubstitutionTo(receiver, (MemberType)declaring, interner);
    }
}