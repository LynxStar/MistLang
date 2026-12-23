using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Opening, string Closing)? EnteringChain(IMistType from, IMistType? slot)
    {
        if(OperatorChains.Steps(from, slot) is not { Count: > 0 } steps)
        {
            return null;
        }

        var casts = string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"));

        return OperatorChains.EntersAbstract(slot) && EnteringBase(steps[^1], slot) is var (opening, closing)
            ? ($"{opening}{casts}", closing)
            : ($"{UnionEntry.Factory(steps[^1], slot)}({casts}", ")");
    }

    /// <summary>
    /// C# joins text with any object, so an enum several operators from a string is joined as the name its
    /// <c>ToString</c> answers. Writing the steps out would join the value and change what the program prints.
    /// </summary>
    private static bool JoinsText(Operator? declared, IMistType? slot)
    {
        return declared is { Modifiers.IsIntrinsic: true, Kind: OperatorKind.Plus } && slot?.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }
}