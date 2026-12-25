namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class PackedRuntime
{
    public static void Emit(CSharpWriter writer)
    {
        using var stream = typeof(PackedRuntime).Assembly.GetManifestResourceStream("Mist.Runtime.MistPacked.cs")!;
        using var reader = new StreamReader(stream);
        writer.WriteLine("using System;");
        writer.WriteLine(reader.ReadToEnd());
    }
}