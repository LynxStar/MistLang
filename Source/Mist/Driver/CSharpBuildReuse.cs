namespace Mist.Driver;

/// <summary>
/// Remembers, in the C# project's own <c>obj/</c>, what a successful build read and wrote. The caller takes
/// <see cref="Inputs"/> before it builds, so an edit made during the build is a difference next time.
/// </summary>
internal sealed class CSharpBuildReuse(Func<string, string?> surroundings)
{
    public static readonly CSharpBuildReuse Default = new(BuildSurroundings.Capture);

    public string? Inputs(string projectPath, string targetFramework)
    {
        try
        {
            var directory = Path.GetDirectoryName(projectPath)!;
            var project = File.ReadAllText(projectPath);
            if(!PlainCSharpProject.Accepts(project)
                || SourceStats(directory) is not { } sources
                || HasForeignImport(projectPath)
                || surroundings(directory) is not { } around
                || GitRevision.Capture(directory) is not { } revision)
            {
                return null;
            }

            return BuildSurroundings.Hash([projectPath, targetFramework, project, around, revision, .. sources]);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string? FindTargetPath(string projectPath, string inputs)
    {
        try
        {
            var stamp = StampPath(projectPath);
            return File.Exists(stamp)
                && File.ReadAllLines(stamp) is [var recordedInputs, var recordedOutputs, var targetPath]
                && recordedInputs == inputs
                && File.Exists(targetPath)
                && recordedOutputs == Outputs(projectPath, targetPath)
                ? targetPath
                : null;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Record(string projectPath, string inputs, string targetPath)
    {
        try
        {
            var stamp = StampPath(projectPath);
            if(Directory.Exists(Path.GetDirectoryName(stamp)))
            {
                SdkReferencePathCacheFile.Replace(stamp, string.Join('\n', inputs, Outputs(projectPath, targetPath), targetPath));
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string StampPath(string projectPath)
    {
        return Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", $"{Path.GetFileName(projectPath)}.mist-stamp");
    }

    private static List<string>? SourceStats(string directory)
    {
        var stats = new List<string>();
        foreach(var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
        }))
        {
            if(entry is DirectoryInfo && (entry.Name.Equals("bin", StringComparison.OrdinalIgnoreCase)
                || entry.Name.Equals("obj", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if(!AddStats(stats, entry))
            {
                return null;
            }
        }

        stats.Sort(StringComparer.Ordinal);
        return stats;
    }

    private static bool AddStats(List<string> stats, FileSystemInfo entry)
    {
        if(entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
            || entry.Extension.Equals(".resx", StringComparison.OrdinalIgnoreCase)
            || entry.Extension.Equals(".user", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if(entry is DirectoryInfo directory)
        {
            return directory.EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                AttributesToSkip = 0,
                IgnoreInaccessible = false,
            }).All(child => AddStats(stats, child));
        }

        stats.Add(BuildSurroundings.Stat(entry.FullName));
        return true;
    }

    private static bool HasForeignImport(string projectPath)
    {
        return RestoredImports(projectPath).Any(file => !Path.GetFileNameWithoutExtension(file)
            .EndsWith(".nuget.g", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> RestoredImports(string projectPath)
    {
        var obj = Path.Combine(Path.GetDirectoryName(projectPath)!, "obj");
        return Directory.Exists(obj)
            ? Directory.EnumerateFiles(obj).Where(file => Path.GetExtension(file).ToLowerInvariant() is ".props" or ".targets")
            : [];
    }

    private static string Outputs(string projectPath, string targetPath)
    {
        return BuildSurroundings.Hash(Directory
            .EnumerateFiles(Path.GetDirectoryName(targetPath)!, "*", SearchOption.AllDirectories)
            .Concat(RestoredImports(projectPath))
            .Order(StringComparer.Ordinal)
            .Select(BuildSurroundings.Stat));
    }
}