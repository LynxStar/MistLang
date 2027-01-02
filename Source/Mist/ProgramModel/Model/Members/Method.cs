using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.StorageWrites;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Model.Members;

internal enum TaskCombiner
{
    None,
    All,
    Any,
}

internal sealed record EmptyStorageCondition(Field Field, int IndexParameter);

internal class Method(
    string name,
    IMistType returnType,
    List<Parameter> parameters,
    MemberModifiers modifiers) : IMethod, IHasTypeParameters, IHasAttributes, IOverload, IStorageWriteMember
{
    public string Name { get; } = name;

    public IMistType ReturnType { get; } = returnType;

    internal bool ReturnTypeIsFailed { get; init; }

    public List<Parameter> ParametersList { get; } = parameters;

    public MemberModifiers Modifiers { get; } = modifiers;

    public bool IsSupplied => (Modifiers.IsIntrinsic && Body is null) || DeclaringType is ConcreteType { IsTargetStored: true };

    public TaskCombiner TaskCombiner { get; init; }

    public SequenceLengthOperation SequenceLengthOperation { get; init; }

    public bool IsProjectedRangeSlice { get; init; }

    public bool IsNativeNewSlot { get; init; }

    public int NativeMetadataToken { get; init; }

    public (ConcreteType Owner, int Token)? NativeOverride { get; init; }

    public bool IsClrStaticInterfaceSlot { get; init; }

    public bool IsTopLevelProgram { get; init; }

    /// <summary>
    /// The <c>Clone</c> the compiler supplies for a type that declares none (ownership-v2 Requirement 8.6). It has no body:
    /// what it copies is <see cref="Construction.CloneDerivation"/>'s to decide and how is each backend's.
    /// </summary>
    public bool IsDerivedClone { get; init; }

    public bool IsSynthesizedDrop { get; init; }

    /// <summary>
    /// The closing a qualified member such as <c>int ISized.Size()</c> implements. Such a member stays in
    /// the type's member lists, so every rule over bodies still sees it, but name lookup never finds it:
    /// it answers only through that closing (explicit-closing-implementations Requirement 5).
    /// </summary>
    public IMistType? ImplementedClosing { get; init; }

    public bool ClrHidesAttribute { get; init; }

    public List<AttributeData> AttributesList { get; } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    public List<TypeParameter> TypeParametersList { get; } = [];

    public List<TypeParameter> EnclosingConditions { get; } = [];

    public string? ConstraintOverloadName { get; internal set; }

    public int? ReturnedLoanParameter { get; internal set; }

    public List<EmptyStorageCondition> EmptyStorageConditions { get; } = [];

    public List<ContextBinding> ContextBindingsList { get; } = [];

    public ThisTier? DeclaredThisTier { get; internal set; }

    public Scope Scope { get; init; } = null!;

    public Block? Body { get; init; }

    /// <summary>
    /// A projected interface member whose CLR declaration carries its own body, so a conformer may leave it
    /// to the native default. Kept apart from <see cref="Body"/>, which only Mist source fills and nothing
    /// may fabricate for a member the compiler never reads the source of.
    /// </summary>
    public bool HasNativeBody { get; init; }

    public NativeSlotKind SlotKind { get; init; }

    public bool ReturnsWholeLoan => ReturnedLoanParameter is not null && ReturnOwnership == OwnershipKind.Borrowed;

    public OwnershipKind ReturnOwnership { get; init; }

    /// <summary>
    /// Null on a member no type declares, such as an extension method or a local function.
    /// <see cref="DeclarationNode"/> is null on a projected or synthesized member, which has no Mist
    /// source to report against.
    /// </summary>
    public MemberType? DeclaringType { get; init; }

    public Storm.Runtime.SyntaxNode? DeclarationNode { get; init; }

    /// <summary>
    /// What the receiver closed a generic extension block's type parameters with, on the copy
    /// <see cref="ExtensionSpecialization"/> makes of one of its methods. That copy substitutes its
    /// parameters and return but shares its type parameters with the declaration, so their
    /// constraints still name the block's and are closed through this instead.
    /// </summary>
    public TypeSubstitution BlockClosing { get; init; } = TypeSubstitution.Empty;

    public ExtensionBlock? ClosedBlock { get; init; }

    public ExtensionBlock? DeclaringBlock { get; init; }

    /// <summary>How a projected CLR extension method takes its receiver. Null for every other method.</summary>
    public ParameterModifier? ClrReceiver { get; init; }

    internal ExtensionBlock? ProjectedBlock { get; init; }

    internal ExtensionBlock? ReceiverBlock => DeclaringBlock ?? ProjectedBlock;

    // A closed signature keeps its body on the canonical declaration, whose parameter and receiver
    // identities remain coherent and whose inferred promises hold for every admitted construction.
    public Method? SourceDeclaration { get; init; }

    /// <summary>A lookup candidate carries its closing while the bound call keeps the declaration's identity.</summary>
    public IMistType? DefaultClosing { get; private set; }

    public Method? DefaultDeclaration { get; private set; }

    public Method AtDefaultClosing(IMistType closing)
    {
        var candidate = (Method)MemberwiseClone();
        candidate.DefaultClosing = closing;
        candidate.DefaultDeclaration = this;
        return candidate;
    }

    internal Method? ConstraintDeclaration { get; private set; }

    internal Method ForConstraintPath()
    {
        var candidate = (Method)MemberwiseClone();
        candidate.ConstraintDeclaration = this;
        return candidate;
    }

    IReadOnlyList<ITypeParameter> IGenericDeclaration.TypeParameters => TypeParametersList;
    IReadOnlyList<IContextBinding> IMethod.ContextBindings => ContextBindingsList;
    IReadOnlyList<(IField Field, int IndexParameter)> IMethod.EmptyStorageConditions =>
        EmptyStorageConditions.ConvertAll(condition => ((IField)condition.Field, condition.IndexParameter));

    IReadOnlyList<IParameter> IMethod.Parameters => ParametersList;
    ThisTier? IMethod.DeclaredThisTier => DeclaredThisTier;
    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;
}