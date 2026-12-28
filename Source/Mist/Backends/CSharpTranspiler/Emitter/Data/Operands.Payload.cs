using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

/// <summary>
/// The storage of what an optional holds, inside the optional's own storage. It is a place only where a test proved
/// the optional holds a value. A member that runs on it changes the value the optional holds, which a copy taken by
/// <see cref="ConvertKind.Unwrap"/> would not.
/// </summary>
internal sealed class PayloadPlace(object? origin, Place optional, IMistType type) : Place(origin, type)
{
    public Place Optional { get; } = optional;

    public override LoweredLocal? Root => Optional.Root;
}