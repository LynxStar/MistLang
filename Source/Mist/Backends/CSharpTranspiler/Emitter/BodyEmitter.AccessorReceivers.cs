using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [field: ThreadStatic]
    internal static string? AccessorReceiverPassing { get; private set; }

    public static void EmitAccessorBlock(
        Block block, StructType? owner, StructType? declaring, bool isReadonly, IEnumerable<string> parameterNames, CSharpWriter writer,
        DiagnosticBag diagnostics)
    {
        using var reach = LocalReceiverReach.Enter(block, owner);
        if(owner is not null && AccessorLocalReceiverLimits.Refuse(block, owner, diagnostics))
        {
            return;
        }

        if(owner is null || !LocalReceiverReach.HasReceivers)
        {
            EmitBlock(block, parameterNames, writer, diagnostics);
            return;
        }

        var previous = EnclosingType;
        var previousWriter = BodyWriter;
        var passing = AccessorReceiverPassing;
        EnclosingType = owner;
        BodyWriter = declaring;
        // Every forwarding local must preserve the original accessor location, even through a nested call.
        AccessorReceiverPassing = isReadonly || owner.IsReadonly ? "in" : "ref";

        try
        {
            EmitBlock(block, parameterNames, writer, diagnostics);
        }
        finally
        {
            EnclosingType = previous;
            BodyWriter = previousWriter;
            AccessorReceiverPassing = passing;
        }
    }
}