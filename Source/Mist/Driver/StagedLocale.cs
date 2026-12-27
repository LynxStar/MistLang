using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Staged.Printing;
using Mist.Driver.Contracts;

namespace Mist.Driver;

internal static class StagedLocale
{
    public static Sources Add(Sources sources, TargetPlatform platform, ProjectOutputType output, Func<string> runtime)
    {
        if(platform != TargetPlatform.Windows || output != ProjectOutputType.Executable)
        {
            return sources;
        }

        var content = $$"""
            #nullable enable annotations
            using System;
            {{runtime()}}

            internal static class LocaleStartup
            {
                [global::System.Runtime.CompilerServices.ModuleInitializer]
                internal static void Initialize()
                {
                    PosixLocale.Apply();
                }
            }
            """;
        return sources with { Files = sources.Files.Add(new SourceFile("__Locale.g.cs", DeclarationOrigin.SupportFile, content)) };
    }

    public static string Runtime()
    {
        using var stream = typeof(StagedLocale).Assembly.GetManifestResourceStream("Mist.Runtime.PosixLocale.cs")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}