namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedRuntime
{
    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine("#nullable enable");
        writer.WriteLine("using System;");
        writer.WriteLine("namespace Mist.Backends.CSharpTranspiler.Runtime;");
        using var bits = typeof(PackedRuntime).Assembly.GetManifestResourceStream("Mist.Runtime.PackedBits.cs")!;
        using var bitReader = new StreamReader(bits);
        writer.WriteLine(bitReader.ReadToEnd().Replace("namespace Mist.Backends.CSharpTranspiler.Runtime;", "", StringComparison.Ordinal));
        using var access = typeof(PackedRuntime).Assembly.GetManifestResourceStream("Mist.Runtime.PackedAccess.cs")!;
        using var accessReader = new StreamReader(access);
        writer.WriteLine(accessReader.ReadToEnd().Replace("namespace Mist.Backends.CSharpTranspiler.Runtime;", "", StringComparison.Ordinal));
    }
}