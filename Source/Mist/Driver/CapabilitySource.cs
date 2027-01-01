using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Printing;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;

namespace Mist.Driver;

internal static class CapabilitySource
{
    public static Sources Add(Sources sources, Representation representation)
    {
        var calls = representation.Signatures.Values.Select(method => method.Adaptation).ToHashSet();
        var scope = representation.Capabilities.Name;
        if(calls.Contains(CallAdaptation.ParseNumber))
        {
            sources = Append(sources, scope, "NumericParsing");
        }

        if(calls.Contains(CallAdaptation.ArrayMember) || calls.Contains(CallAdaptation.TextIndex))
        {
            sources = Append(sources, scope, "ArrayOperations");
        }

        if(calls.Contains(CallAdaptation.TextFormat) || calls.Contains(CallAdaptation.TextSequence))
        {
            sources = Append(sources, scope, "TextOperations");
        }

        return sources;
    }

    internal static Sources Append(Sources sources, string scope, string name)
    {
        using var stream = typeof(CapabilitySource).Assembly.GetManifestResourceStream($"Mist.Runtime.{name}.cs")!;
        using var reader = new StreamReader(stream);
        const string declaration = "namespace Mist.Backends.CSharpTranspiler.Runtime;";
        var source = reader.ReadToEnd();
        var body = source[(source.IndexOf(declaration, StringComparison.Ordinal) + declaration.Length)..];
        var content = $$"""
            #nullable enable
            namespace {{scope}};
            using global::System;
            using global::System.Collections.Generic;
            using global::System.Globalization;
            using global::System.Linq;
            {{body}}
            """;
        return sources with { Files = sources.Files.Add(new SourceFile($"{scope}.{name}.g.cs", DeclarationOrigin.SupportFile, content)) };
    }
}