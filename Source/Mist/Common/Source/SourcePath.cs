namespace Mist.Common.Source;

internal static class SourcePath
{
    public static string? GetRelativePathWithin(string directory, string path)
    {
        var relativePath = Path.GetRelativePath(directory, path);
        if(Path.IsPathRooted(relativePath)
            || relativePath == ".."
            || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        return relativePath;
    }
}