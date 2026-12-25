using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [field: ThreadStatic]
    internal static string? AccessorReceiverPassing { get; private set; }

    [ThreadStatic]
    private static (ConcreteType Owner, StructType? Writer)? accessorBody;

    /// <summary>
    /// The type an unqualified call or property access of the current body names its member on. An accessor body has no
    /// <see cref="EnclosingType"/>, which also selects how a body passes and captures its receiver.
    /// </summary>
    internal static IMistType? ImplicitReceiver => EnclosingType ?? accessorBody?.Owner;

    internal static StructType? ImplicitWriter => EnclosingType is null ? accessorBody?.Writer : BodyWriter;

    public static IDisposable? EnterAccessorBody(ConcreteType? owner, MemberType? declaring)
    {
        if(owner is null)
        {
            return null;
        }

        var previous = accessorBody;
        accessorBody = (owner, declaring as StructType);
        return new AccessorBodyScope(previous);
    }

    public static void EmitAccessorBlock(
        Block block, StructType? owner, StructType? declaring, bool isReadonly, IEnumerable<string> parameterNames, CSharpWriter writer,
        DiagnosticBag diagnostics, bool unit = false)
    {
        void EmitAccessorBody()
        {
            if(unit)
            {
                EmitReturningUnit(true, block, writer, diagnostics);
            }
            else
            {
                EmitBlock(block, parameterNames, writer, diagnostics);
            }
        }

        using var reach = LocalReceiverReach.Enter(block, owner);
        if(owner is not null && AccessorLocalReceiverLimits.Refuse(block, owner, diagnostics))
        {
            return;
        }

        if(owner is null || !LocalReceiverReach.HasReceivers)
        {
            EmitAccessorBody();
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
            EmitAccessorBody();
        }
        finally
        {
            EnclosingType = previous;
            BodyWriter = previousWriter;
            AccessorReceiverPassing = passing;
        }
    }

    private sealed class AccessorBodyScope((ConcreteType Owner, StructType? Writer)? previous) : IDisposable
    {
        public void Dispose()
        {
            accessorBody = previous;
        }
    }
}