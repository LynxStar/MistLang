using System.Collections;
using System.Security.Cryptography;
using System.Text;

namespace Mist.Driver;

/// <summary>
/// Everything outside a plain SDK project that its build or restore reads. <see langword="null"/> means something
/// was found whose own inputs are unbounded, such as a <c>Directory.Build.props</c>, so no earlier result may stand
/// in for running <c>dotnet</c>. An SDK, pack or workload directory is identified by its version, not its contents.
/// </summary>
internal static class BuildSurroundings
{
    private static readonly string[] Unbounded =
        ["Directory.Build.props", "Directory.Build.targets", "Directory.Build.rsp", "Directory.Packages.props", "global.json"];

    private static readonly string[] Observed =
        [".editorconfig", ".globalconfig", "nuget.config", "NuGet.config", "NuGet.Config"];

    private static readonly string[] RedirectingNames =
    [
        "Props", "Targets", "BaseOutputPath", "BaseIntermediateOutputPath", "ArtifactsPath", "UseArtifactsOutput",
        "MSBuildProjectExtensionsPath", "MSBuildUserExtensionsPath", "PublishProfile", "CodeAnalysisRuleSet", "RestoreConfigFile",
    ];

    private static readonly HashSet<string> MachineVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "HOME", "TEMP", "TMP", "TMPDIR", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "ALLUSERSPROFILE", "PUBLIC",
        "ProgramData", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)",
        "CommonProgramW6432", "SystemDrive", "SystemRoot", "windir", "ComSpec", "HOMEDRIVE", "HOMEPATH", "LOGONSERVER",
    };

    private static readonly HashSet<string> ShellVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        "_", "PWD", "OLDPWD", "SHLVL", "WT_SESSION", "TERM_SESSION_ID", BuildChain.VariableName,
    };

    public static string? Capture(string directory)
    {
        try
        {
            var facts = new List<string>();
            return AddSdk(facts) is { } properties
                && AddEnvironment(facts, Environment.GetEnvironmentVariables(), properties, directory)
                && AddAncestors(facts, directory)
                && AddUserConfiguration(facts)
                ? Hash(facts)
                : null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Hash(IEnumerable<string> facts)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', facts))));
    }

    public static string Stat(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? $"{path}\t{file.Length}\t{file.LastWriteTimeUtc.Ticks}" : $"{path}\t-";
    }

    internal static bool AddEnvironment(
        List<string> facts, IDictionary variables, IReadOnlySet<string> sdkProperties, string directory)
    {
        var entries = new List<string>();
        foreach(DictionaryEntry variable in variables)
        {
            var name = (string)variable.Key;
            if(RedirectingNames.Any(part => name.Contains(part, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            if(ShellVariables.Contains(name))
            {
                continue;
            }

            entries.Add($"{name}={variable.Value}");
            if(MachineVariables.Contains(name))
            {
                continue;
            }

            var values = ((string?)variable.Value ?? "")
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if(sdkProperties.Contains(name) && !name.Equals("DOTNET_HOST_PATH", StringComparison.OrdinalIgnoreCase)
                && values.Any(value => value.AsSpan().ContainsAny('/', '\\') || Path.Exists(Path.Combine(directory, value))))
            {
                return false;
            }

            entries.AddRange(values.Select(value => Path.Combine(directory, value)).Where(File.Exists).Select(Stat));
        }

        entries.Sort(StringComparer.Ordinal);
        facts.AddRange(entries);
        return true;
    }

    internal static bool AddAncestors(List<string> facts, string directory)
    {
        for(var current = new DirectoryInfo(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            if(Unbounded.Any(name => File.Exists(Path.Combine(current.FullName, name))))
            {
                return false;
            }

            facts.AddRange(Observed.Select(name => Stat(Path.Combine(current.FullName, name))));
        }

        return true;
    }

    private static HashSet<string>? AddSdk(List<string> facts)
    {
        var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
        string?[] first = [Path.GetDirectoryName(Environment.ProcessPath), Environment.CurrentDirectory];
        var found = first
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => Path.Combine(folder!, name))
            .FirstOrDefault(File.Exists);
        if(found is null)
        {
            return null;
        }

        var host = File.ResolveLinkTarget(found, returnFinalTarget: true)?.FullName ?? Path.GetFullPath(found);
        var root = Path.GetDirectoryName(host)!;
        if(!Directory.Exists(Path.Combine(root, "sdk")))
        {
            return null;
        }

        facts.Add(Stat(host));
        AddDirectoryNames(facts, Path.Combine(root, "sdk"), depth: 0);
        AddDirectoryNames(facts, Path.Combine(root, "packs"), depth: 1);
        var userRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet");
        foreach(var installation in new[] { root, userRoot })
        {
            AddDirectoryNames(facts, Path.Combine(installation, "sdk-manifests"), depth: 2);
            AddFiles(facts, Path.Combine(installation, "metadata", "workloads"), "*");
        }

        return SdkPropertyNames.Find(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".mist", "sdk-properties.cache"),
            Hash(facts),
            [
                Path.Combine(root, "sdk"), Path.Combine(root, "packs"),
                Path.Combine(root, "sdk-manifests"), Path.Combine(userRoot, "sdk-manifests"),
            ]);
    }

    private static bool AddUserConfiguration(List<string> facts)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] nuget =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NuGet"),
            Path.Combine(profile, ".nuget", "NuGet"),
            Path.Combine(profile, ".config", "NuGet"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "NuGet", "Config"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NuGet", "Config"),
            "/etc/opt/NuGet/Config",
            "/Library/Application Support/NuGet/Config",
        ];
        foreach(var folder in nuget.Where(Path.IsPathRooted))
        {
            AddFiles(facts, folder, "*.config");
        }

        var extensions = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "MSBuild");
        return !Directory.Exists(extensions)
            || !Directory.EnumerateFiles(extensions, "*", SearchOption.AllDirectories).Any();
    }

    private static void AddDirectoryNames(List<string> facts, string folder, int depth)
    {
        if(Directory.Exists(folder))
        {
            facts.AddRange(Directory.EnumerateDirectories(folder, "*", new EnumerationOptions
            {
                RecurseSubdirectories = depth > 0,
                MaxRecursionDepth = depth,
                IgnoreInaccessible = false,
            }).Order(StringComparer.Ordinal));
        }
    }

    private static void AddFiles(List<string> facts, string folder, string pattern)
    {
        if(Directory.Exists(folder))
        {
            facts.AddRange(Directory.EnumerateFiles(folder, pattern, new EnumerationOptions
            {
                RecurseSubdirectories = true,
                MatchCasing = MatchCasing.CaseInsensitive,
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
            }).Order(StringComparer.Ordinal).Select(Stat));
        }
    }
}