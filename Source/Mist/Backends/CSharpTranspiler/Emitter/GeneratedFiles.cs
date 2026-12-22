using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class GeneratedFiles
{
    private readonly List<GeneratedSource> sources = [];
    private readonly HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);

    public int Count => sources.Count;

    public string Last => sources[^1].Path;

    public void Add(string path, string text, IReadOnlyList<MistType>? declares = null, (int Start, int End)? topLevelStatements = null)
    {
        sources.Add(new GeneratedSource(path, text, declares ?? [], topLevelStatements));
        _ = paths.Add(path);
    }

    /// <summary>
    /// The path itself, or a numbered neighbour once another file holds it: projects may share a namespace
    /// root, and some file systems ignore case.
    /// </summary>
    public string Vacant(string path)
    {
        var vacant = path;
        for(var copy = 2; paths.Contains(vacant); copy++)
        {
            vacant = Path.ChangeExtension(path, $".{copy}{Path.GetExtension(path)}");
        }

        return vacant;
    }

    public void Write(NamespaceIndex index, Func<string, Type?>? clrType, List<string> written)
    {
        var resolved = NameResolution.Resolve(sources, index, clrType);
        for(var i = 0; i < sources.Count; i++)
        {
            if(Path.GetDirectoryName(sources[i].Path) is { } directory)
            {
                _ = Directory.CreateDirectory(directory);
            }

            File.WriteAllText(sources[i].Path, resolved[i]);
            written.Add(sources[i].Path);
        }
    }
}