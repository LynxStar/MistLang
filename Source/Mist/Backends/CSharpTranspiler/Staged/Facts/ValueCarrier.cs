using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal static class ValueCarrier
{
    public static (bool Length, LiftedType? Literal) Read(IMistType owner, TypeParameter slot)
    {
        return RuntimeValues.Carrier(owner, slot);
    }
}