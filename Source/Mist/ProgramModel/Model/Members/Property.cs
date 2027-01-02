using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Members;

internal sealed class Property(
    string name,
    IMistType type,
    MemberModifiers modifiers) : IProperty, IHasAttributes, IStorageWriteMember
{
    public string Name { get; } = name;

    public IMistType Type { get; } = type;

    public bool TypeIsFailed { get; init; }

    public MemberModifiers Modifiers { get; } = modifiers;

    public bool IsSupplied => (Modifiers.IsIntrinsic && Getter is not { Body: not null }) || DeclaringType is ConcreteType { IsTargetStored: true };

    public Property? StorageSource { get; init; }

    public int? StorageElementIndex { get; init; }

    public Scope? Scope { get; init; }

    public MemberType? DeclaringType { get; init; }

    public ExtensionBlock? DeclaringBlock { get; init; }

    public Storm.Runtime.SyntaxNode? DeclarationNode { get; init; }

    public TypeParameter? ProjectedParameter { get; init; }

    public NativeSlotKind SlotKind { get; init; }

    public IMistType? ImplementedClosing { get; init; }

    public List<AttributeData> AttributesList { get; } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    public PropertyAccessor? Getter { get; init; }

    public PropertyAccessor? Setter { get; init; }

    public bool UsesBackingField { get; internal set; }

    public bool IsProjectedStorage => !Modifiers.IsStatic && Getter is { IsAuto: true } && Setter is null or { IsAuto: true }
        && DeclaringType is ClassType { DisciplineSlot: { } slot } holder
        && (Type is UnionType union ? union.Constituents.Any(part => Holds(part, slot)) && union.Constituents.All(part => Holds(part, slot)
            || (part is TypeParameter { DeclaringMethod: null } companion && holder.TypeParametersList.Contains(companion))) : Holds(Type, slot));

    private static bool Holds(IMistType type, TypeParameter slot)
    {
        return ReferenceEquals(type is IQualifiedType qualified ? qualified.ReferentType : type, slot);
    }

    public bool HasBackingStorage => UsesBackingField || Getter is { IsAuto: true } || Setter is { IsAuto: true };

    /// <summary>
    /// Settable for the same reason <see cref="Field.Initializer"/> is.
    /// </summary>
    public Expression? Initializer { get; internal set; }

    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;
}