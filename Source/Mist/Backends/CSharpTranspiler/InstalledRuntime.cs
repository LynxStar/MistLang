using System.Runtime.InteropServices;

namespace Mist.Backends.CSharpTranspiler;

internal static class InstalledRuntime
{
    public static string Directory()
    {
        return Directory(typeof(object).Assembly.Location, Root(), Environment.Version) ?? RuntimeEnvironment.GetRuntimeDirectory();
    }

    /// <summary>
    /// <paramref name="coreLibrary"/> is empty in a compiler published as a single file, which reads the framework installed
    /// under <paramref name="root"/> instead.
    /// </summary>
    internal static string? Directory(string coreLibrary, string? root, Version version)
    {
        if(Path.GetDirectoryName(coreLibrary) is { Length: > 0 } beside && System.IO.Directory.Exists(beside))
        {
            return beside;
        }

        var shared = root is null ? null : Path.Combine(root, "shared", "Microsoft.NETCore.App");
        if(!System.IO.Directory.Exists(shared))
        {
            return null;
        }

        var installed = System.IO.Directory.GetDirectories(shared).OrderByDescending(Path.GetFileName, StringComparer.Ordinal).ToArray();
        return Array.Find(installed, path => Path.GetFileName(path).StartsWith($"{version.Major}.{version.Minor}.", StringComparison.Ordinal))
            ?? installed.FirstOrDefault();
    }

    public static string? Root()
    {
        var configured = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if(!string.IsNullOrEmpty(configured) && System.IO.Directory.Exists(configured))
        {
            return configured;
        }

        var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet");
        string[] candidates = OperatingSystem.IsWindows()
            ? [Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet"), profile]
            : ["/usr/local/share/dotnet", "/usr/share/dotnet", profile];
        return Array.Find(candidates, candidate => System.IO.Directory.Exists(Path.Combine(candidate, "shared", "Microsoft.NETCore.App")));
    }
}