using System.Numerics;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal readonly record struct SlotInterval(BigInteger? Low, BigInteger? High);

internal sealed record SlotTest(TypeParameter Slot, IReadOnlyList<SlotInterval> Intervals)
{
    public TypeParameter? Witness { get; init; }

    public IReadOnlyList<int> Path { get; init; } = [];
}