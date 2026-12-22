using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    private const string TrackedRelease = "ǀreleaseTracked";

    [field: ThreadStatic]
    public static bool NeedsTrackedRelease { get; private set; }

    public static void EmitTrackedRelease(IMistType type, CSharpWriter writer)
    {
        const string state = "ǀconstruction";
        var release = DropInsertion.EndChain("this", type, blocking: true, state);
        writer.WriteLine($"internal void {TrackedRelease}({Runtime()}.State {state}) {{ {release} }}");
    }

    private static void EmitOpenStorageRelease(CSharpWriter writer)
    {
        var method = TypeNames.Of("System.Reflection.MethodInfo");
        var flags = TypeNames.Of("System.Reflection.BindingFlags");
        writer.WriteLine("private static class TrackedDrop<T>");
        using(writer.Block())
        {
            writer.WriteLine($"internal static readonly {method}? Method = ({TypeNames.Of("System.Nullable")}.GetUnderlyingType(typeof(T)) ?? typeof(T))");
            writer.WriteLine($"    .GetMethod(\"{TrackedRelease}\", {flags}.Instance | {flags}.NonPublic, [typeof(State)]);");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static void ReleaseTracked<T>(T value, State constructed)");
        using(writer.Block())
        {
            writer.WriteLine("if (value is not null && TrackedDrop<T>.Method is { } drop)");
            using(writer.Block())
            {
                writer.WriteLine($"_ = drop.Invoke(value, {flags}.DoNotWrapExceptions, null, [constructed], null);");
            }
        }

        writer.WriteBlankLine();
    }
}