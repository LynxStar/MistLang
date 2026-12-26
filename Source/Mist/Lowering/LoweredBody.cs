using Mist.ProgramModel.Contracts.Types;

namespace Mist.Lowering;

/// <summary>
/// One method body after lowering: evaluation order, temporaries, storage locations, conversions and releases are all
/// written down, so a consumer walks it without deciding any of them again. Spike (MIST-4560): see
/// <c>spikes/backend/lowered-bodies/NOTES.md</c>.
/// </summary>
internal sealed class LoweredBody(object origin, IReadOnlyList<LoweredLocal> parameters, LoweredLocal? self, LoweredBlock block)
{
    /// <summary>
    /// The bound body this was lowered from.
    /// </summary>
    public object Origin { get; } = origin;

    public IReadOnlyList<LoweredLocal> Parameters { get; } = parameters;

    /// <summary>
    /// The receiver of an instance member, or null for a static one.
    /// </summary>
    public LoweredLocal? Self { get; } = self;

    public LoweredBlock Block { get; } = block;
}

internal enum LoweredLocalKind
{
    /// <summary>
    /// The receiver. In a member of a value type it names the storage the member was called on.
    /// </summary>
    Self,
    Parameter,

    /// <summary>
    /// A local the program declared.
    /// </summary>
    Declared,

    /// <summary>
    /// A local the lowering introduced. It is assigned exactly once on every path that reads it.
    /// </summary>
    Temporary,
    OwnershipFlag,
}

/// <summary>
/// A local of a lowered body. Identity is the object; <see cref="Name"/> is only a hint for whoever spells it, since two
/// locals of one body may share a name.
/// </summary>
internal sealed class LoweredLocal(string name, IMistType type, LoweredLocalKind kind, object? origin)
{
    public string Name { get; } = name;

    public IMistType Type { get; } = type;

    public LoweredLocalKind Kind { get; } = kind;

    /// <summary>
    /// The bound local or parameter, or for a temporary the bound node whose value it holds.
    /// </summary>
    public object? Origin { get; } = origin;

    public bool IsTemporary => Kind is LoweredLocalKind.Temporary or LoweredLocalKind.OwnershipFlag;
}