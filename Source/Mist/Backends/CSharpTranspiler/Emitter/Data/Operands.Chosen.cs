using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Data;

/// <summary>
/// One of several places, picked by a number computed where the choice was made. Every part of every candidate is
/// already evaluated, so naming the place again later reads nothing new and runs nothing twice.
/// </summary>
internal sealed class ChosenPlace(object? origin, Operand choice, IReadOnlyList<Place> places, IMistType type) : Place(origin, type)
{
    public Operand Choice { get; } = choice;

    public IReadOnlyList<Place> Places { get; } = places;

    public override LoweredLocal? Root => null;
}