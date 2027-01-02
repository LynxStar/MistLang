using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Members;

internal sealed class Indexer(
    IMistType type,
    List<Parameter> parameters,
    MemberModifiers modifiers) : IIndexer, IHasAttributes, IOverload, IStorageWriteMember
{
    public IMistType Type { get; } = type;

    internal TypeParameter? ReadCondition { get; init; }

    internal bool TypeIsFailed { get; init; }

    public List<Parameter> ParametersList { get; } = parameters;

    public MemberModifiers Modifiers { get; } = modifiers;

    public bool IsSupplied => (Modifiers.IsIntrinsic && Getter is not { Body: not null }) || DeclaringType is ConcreteType { IsTargetStored: true };

    public Scope? Scope { get; init; }

    public MemberType? DeclaringType { get; init; }

    public Storm.Runtime.SyntaxNode? DeclarationNode { get; init; }

    public NativeSlotKind SlotKind { get; init; }

    public CountedSlice? ProjectedSlice { get; init; }

    public List<AttributeData> AttributesList { get; } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    public PropertyAccessor? Getter { get; init; }

    public PropertyAccessor? Setter { get; init; }

    List<TypeParameter> IOverload.TypeParametersList => [];
    IReadOnlyList<IParameter> IIndexer.Parameters => ParametersList;
    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;
}