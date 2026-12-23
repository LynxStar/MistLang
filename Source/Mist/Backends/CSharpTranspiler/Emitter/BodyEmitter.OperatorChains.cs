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
        return OperatorChains.Steps(from, slot) is { Count: > 0 } steps
            ? ($"{UnionEntry.Factory(steps[^1], slot)}({string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"))}", ")")
            : null;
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