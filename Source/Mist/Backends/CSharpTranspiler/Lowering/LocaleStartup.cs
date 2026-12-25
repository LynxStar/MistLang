using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Driver.Contracts;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class LocaleStartup
{
    private const string RuntimeResource = "Mist.Runtime.PosixLocale.cs";

    public static string? Source(CompilerOptions options)
    {
        if(options.OutputType != ProjectOutputType.Executable || options.EffectivePlatform != TargetPlatform.Windows)
        {
            return null;
        }

        var writer = new CSharpWriter();

        // MSBuild reads a .g.cs with nullable annotations off; the runtime is written for the context Mist compiles it in.
        writer.WriteLine("#nullable enable");
        writer.WriteLine("using System;");
        writer.Append(RuntimeSource().TrimEnd());
        writer.AppendLine();
        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistLocaleStartup");

        using(writer.Block())
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.ModuleInitializer")}]");
            writer.WriteLine("internal static void Initialize()");

            using(writer.Block())
            {
                writer.WriteLine($"{TypeNames.Of("Mist.Backends.CSharpTranspiler.Runtime.PosixLocale")}.Apply();");
            }
        }

        return writer.ToString();
    }

    public static void EmitFile(CompilerOptions options, string outputDir, GeneratedFiles files)
    {
        if(Source(options) is not { } source)
        {
            return;
        }

        files.Add(Path.Combine(outputDir, "__Locale.g.cs"), source);
    }

    private static string RuntimeSource()
    {
        using var stream = typeof(LocaleStartup).Assembly.GetManifestResourceStream(RuntimeResource)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}