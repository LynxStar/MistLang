namespace Mist.Driver;

/// <summary>
/// A cached text whose first line covers both the key it was written for and the text itself, so an entry that is
/// out of date or damaged in any way reads as absent.
/// </summary>
internal static class KeyedCacheFile
{
    public static string? Read(string path, string key)
    {
        if(!File.Exists(path))
        {
            return null;
        }

        var entry = File.ReadAllText(path);
        var end = entry.IndexOf('\n');
        if(end < 0)
        {
            return null;
        }

        var contents = entry[(end + 1)..];
        return entry[..end] == BuildSurroundings.Hash([key, contents]) ? contents : null;
    }

    public static void Write(string path, string key, string contents)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SdkReferencePathCacheFile.Replace(path, $"{BuildSurroundings.Hash([key, contents])}\n{contents}");
    }
}