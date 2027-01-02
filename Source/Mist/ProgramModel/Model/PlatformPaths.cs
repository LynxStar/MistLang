namespace Mist.ProgramModel.Model;

internal sealed class PlatformPaths : ISourcePaths
{
    public static PlatformPaths Instance { get; } = new();

    public string? FolderOf(string path)
    {
        return Path.GetDirectoryName(path);
    }

    public string RelativeTo(string folder, string path)
    {
        return Path.GetRelativePath(folder, path);
    }

    public string StemOf(string path)
    {
        return Path.GetFileNameWithoutExtension(path);
    }
}