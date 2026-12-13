using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class GeneratedFiles
{
    private readonly List<GeneratedSource> sources = [];

    public int Count => sources.Count;

    public string Last => sources[^1].Path;

    public void Add(string path, string text, IReadOnlyList<MistType>? declares = null, (int Start, int End)? topLevelStatements = null)
    {
        sources.Add(new GeneratedSource(path, text, declares ?? [], topLevelStatements));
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