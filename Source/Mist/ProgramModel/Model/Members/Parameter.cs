using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Model.Members;

internal sealed class Parameter(
    string name,
    IMistType type,
    ParameterModifier modifier = default) : IParameter, IHasAttributes
{
    public string Name { get; } = name;

    public IMistType Type { get; internal set; } = type;

    public ParameterModifier Modifier { get; } = modifier;

    public OwnershipKind RetainedOwnership { get; internal set; }

    public bool IsRetainedByReceiver => RetainedOwnership != OwnershipKind.Unrestricted;

    internal bool IsFailed { get; set; }

    public ParameterNode? DeclarationNode { get; init; }

    public bool RefPrecedesOwnership { get; init; }

    /// <summary>
    /// Declared with <c>params</c>, so the call site supplies a flat comma-separated list where this
    /// one slot stands. True for both spellings: a value pack (<c>params TArgs args</c>), whose type
    /// is the tuple the pack expands to, and the homogeneous form (<c>params string[] parts</c>),
    /// whose type is a real array.
    /// </summary>
    public bool IsFlattened { get; internal set; }

    /// <summary>
    /// Optional in the CLR metadata it was projected from, so a call may omit it from the end of its
    /// argument list and the native callee supplies its default. Mist declares no such parameter, and the
    /// default is never evaluated by the compiler.
    /// </summary>
    public bool HasNativeDefault { get; init; }

    /// <summary>
    /// <see cref="Type"/> stays non-optional when this is set; see <see cref="Construction.Binding.ClrInboundLifting"/>.
    /// </summary>
    public bool ClrDeclaresNullable { get; init; }

    public bool ClrLeavesNull { get; init; }

    public bool IsClrProjected { get; init; }

    public ArgumentReading Reading { get; init; }

    public bool ClrHidesAttribute { get; init; }

    public List<AttributeData> AttributesList { get; } = [];

    public List<DeclaredAttribute> DeclaredAttributesList { get; } = [];

    IReadOnlyList<AttributeData> IHasAttributes.Attributes => AttributesList;
}