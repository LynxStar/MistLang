namespace Mist.Driver;

/// <summary>
/// The commit the SDK writes into an assembly's informational version, which changes a C# project's output without
/// changing any of its files. <see langword="null"/> means the repository's current commit could not be read.
/// </summary>
internal static class GitRevision
{
    public static string? Capture(string directory)
    {
        for(var current = new DirectoryInfo(Path.GetFullPath(directory)); current is not null; current = current.Parent)
        {
            var git = Path.Combine(current.FullName, ".git");
            if(Directory.Exists(git))
            {
                return Read(git);
            }

            if(File.Exists(git))
            {
                const string prefix = "gitdir:";
                var link = File.ReadAllText(git).Trim();
                return link.StartsWith(prefix, StringComparison.Ordinal)
                    ? Read(Path.GetFullPath(link[prefix.Length..].Trim(), current.FullName))
                    : null;
            }
        }

        return "no repository";
    }

    private static string? Read(string gitDirectory)
    {
        var headPath = Path.Combine(gitDirectory, "HEAD");
        if(!File.Exists(headPath))
        {
            return null;
        }

        var commonPath = Path.Combine(gitDirectory, "commondir");
        var common = File.Exists(commonPath)
            ? Path.GetFullPath(File.ReadAllText(commonPath).Trim(), gitDirectory)
            : gitDirectory;
        var config = BuildSurroundings.Stat(Path.Combine(common, "config"));

        const string symbolic = "ref:";
        var head = File.ReadAllText(headPath).Trim();
        if(!head.StartsWith(symbolic, StringComparison.Ordinal))
        {
            return $"{head}\n{config}";
        }

        var name = head[symbolic.Length..].Trim();
        var loose = new[] { gitDirectory, common }.Select(root => Path.Combine(root, name)).FirstOrDefault(File.Exists);
        if(loose is not null)
        {
            var commit = File.ReadAllText(loose).Trim();
            return commit.StartsWith(symbolic, StringComparison.Ordinal) ? null : $"{commit}\n{config}";
        }

        var packed = Path.Combine(common, "packed-refs");
        var line = File.Exists(packed)
            ? File.ReadLines(packed).FirstOrDefault(entry => entry.EndsWith($" {name}", StringComparison.Ordinal))
            : null;
        return line is null ? null : $"{line}\n{config}";
    }
}