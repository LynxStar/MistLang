namespace Mist.ProgramModel.Model;

internal interface ISourcePaths
{
    string? FolderOf(string path);
    string RelativeTo(string folder, string path);
    string StemOf(string path);
}

internal static class SourcePaths
{
    public static string RelativeFolder(string? sourcePath, string? projectFolder, ISourcePaths paths)
    {
        var path = sourcePath ?? "";
        var project = projectFolder ?? "";
        if(path.Length == 0 || project.Length == 0)
        {
            return "";
        }

        var folder = paths.FolderOf(path) ?? "";
        if(folder.Length == 0)
        {
            return "";
        }

        var relative = paths.RelativeTo(project, folder);
        return relative == "." ? "" : relative;
    }
}