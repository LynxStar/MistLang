using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal static class MistReferenceIdentity
{
    private sealed record Identity(int Value);
    private static readonly ConditionalWeakTable<object, Identity> identities = new();
    private static readonly ConcurrentQueue<object> observations = new();
    private static readonly ConcurrentDictionary<string, object> files = new();
    private static int next;
    private static int sequence;

    static MistReferenceIdentity()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            var directory = Environment.GetEnvironmentVariable("MIST_REFERENCE_IDENTITIES");
            if(directory is null)
            {
                return;
            }

            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, Environment.ProcessId + ".json"), JsonSerializer.Serialize(new
            {
                schema = 1, pid = Environment.ProcessId,
                roslyn = typeof(CSharpCompilation).Assembly.FullName,
                roslynPath = typeof(CSharpCompilation).Assembly.Location,
                roslynSha256 = Hash(File.ReadAllBytes(typeof(CSharpCompilation).Assembly.Location)),
                files, observations = observations.ToArray(),
            }));
        };
    }

    private static int Id(object value)
    {
        return identities.GetValue(value, _ => new Identity(Interlocked.Increment(ref next))).Value;
    }

    private static string Hash(byte[] value)
    {
        return Convert.ToHexStringLower(SHA256.HashData(value));
    }

    private static object Reference(MetadataReference reference)
    {
        var file = (reference as PortableExecutableReference)?.FilePath;
        if(file is not null)
        {
            _ = files.GetOrAdd(file, path => new
            {
                bytes = new FileInfo(path).Length,
                sha256 = Hash(File.ReadAllBytes(path)),
                assembly = AssemblyName.GetAssemblyName(path).FullName,
            });
        }

        return new
        {
            id = Id(reference), type = reference.GetType().FullName, file, reference.Display,
            kind = reference.Properties.Kind.ToString(), aliases = reference.Properties.Aliases.ToArray(),
            reference.Properties.EmbedInteropTypes,
        };
    }

    private static object Tree(SyntaxTree tree)
    {
        var text = tree.GetText();
        var source = text.ToString();
        var options = (CSharpParseOptions)tree.Options;
        return new
        {
            id = Id(tree), tree.FilePath, source, sha256 = Hash(Encoding.UTF8.GetBytes(source)),
            encoding = text.Encoding?.WebName, checksumAlgorithm = text.ChecksumAlgorithm.ToString(),
            languageVersion = options.LanguageVersion.ToString(), specifiedLanguageVersion = options.SpecifiedLanguageVersion.ToString(),
            kind = options.Kind.ToString(), documentationMode = options.DocumentationMode.ToString(),
            symbols = options.PreprocessorSymbolNames.ToArray(), features = options.Features.ToArray(),
        };
    }

    internal static T Observe<T>(string site, T value)
    {
        if(Environment.GetEnvironmentVariable("MIST_REFERENCE_IDENTITIES") is null)
        {
            return value;
        }

        object? detail = value switch
        {
            MetadataReference reference => Reference(reference),
            SyntaxTree tree => Tree(tree),
            CSharpCompilation compilation => new
            {
                id = Id(compilation), compilation.AssemblyName,
                trees = compilation.SyntaxTrees.Select(Tree).ToArray(),
                references = compilation.References.Select(Reference).ToArray(),
                options = new
                {
                    outputKind = compilation.Options.OutputKind.ToString(),
                    optimization = compilation.Options.OptimizationLevel.ToString(),
                    nullable = compilation.Options.NullableContextOptions.ToString(),
                    compilation.Options.AllowUnsafe, compilation.Options.CheckOverflow,
                    compilation.Options.Deterministic, compilation.Options.ConcurrentBuild,
                    compilation.Options.Platform, compilation.Options.WarningLevel,
                    compilation.Options.MainTypeName, compilation.Options.ModuleName,
                    compilation.Options.CryptoKeyFile, compilation.Options.CryptoKeyContainer,
                    compilation.Options.DelaySign, compilation.Options.PublicSign,
                    compilation.Options.GeneralDiagnosticOption, compilation.Options.SpecificDiagnosticOptions,
                    compilation.Options.ReportSuppressedDiagnostics, compilation.Options.MetadataImportOptions,
                    compilation.Options.Usings,
                },
            },
            _ => null,
        };
        var callers = new StackTrace().GetFrames().Select(frame => frame.GetMethod())
            .Where(method => method?.DeclaringType is not null && method.DeclaringType != typeof(MistReferenceIdentity))
            .Where(method => method!.DeclaringType!.Assembly == typeof(MistReferenceIdentity).Assembly)
            .Select(method => method!.DeclaringType!.FullName + "." + method.Name).ToArray();
        observations.Enqueue(new { sequence = Interlocked.Increment(ref sequence), site, callers, detail });
        return value;
    }
}
