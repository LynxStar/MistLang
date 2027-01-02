using System.Text;
using Mist.Driver.Generators;

namespace Mist.Tests.Driver.Generators;

internal sealed class MemoryGeneratorFiles : IGeneratorFiles
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly Dictionary<string, byte[]> content = new(StringComparer.FromComparison(PathComparison));

    public bool Exists(string path)
    {
        return content.ContainsKey(Path.GetFullPath(path));
    }

    public byte[] Read(string path)
    {
        return content[Path.GetFullPath(path)];
    }

    public void Write(string path, byte[] bytes)
    {
        content[Path.GetFullPath(path)] = bytes;
    }

    public IEnumerable<string> Files(string folder)
    {
        var prefix = Path.GetFullPath(folder);
        if(!Path.EndsInDirectorySeparator(prefix))
        {
            prefix += Path.DirectorySeparatorChar;
        }

        return content.Keys.Where(path => path.StartsWith(prefix, PathComparison));
    }

    public void Remove(string path)
    {
        _ = content.Remove(Path.GetFullPath(path));
    }

    public string Text(string path)
    {
        return Encoding.UTF8.GetString(Read(path));
    }

    public void Put(string path, string text)
    {
        Write(path, Encoding.UTF8.GetBytes(text));
    }
}