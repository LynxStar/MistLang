namespace Mist.Backends.CSharpTranspiler.Naming;

internal sealed record NameOccurrence(int Start, string Name, int Block);

internal sealed record ReferenceOccurrence(int Start, int Length, TypeReference Reference, string Namespace, bool InCode, int Hole, int Block);

internal sealed record InterpolationHole(int Start, int End);

internal sealed class ScannedSource
{
    public List<string> Usings { get; } = [];

    public List<int> BlockParents { get; } = [-1];

    public List<int> BlockStarts { get; } = [0];

    public List<(string Namespace, string Name)> Declarations { get; } = [];

    public List<(string Name, int Header, int Body)> TypeBodies { get; } = [];

    public List<NameOccurrence> Names { get; } = [];

    public List<ReferenceOccurrence> References { get; } = [];

    public List<InterpolationHole> Holes { get; } = [];

    public IEnumerable<string> NamesWithin(int start, int end)
    {
        return Names.Where(name => name.Start >= start && name.Start < end).Select(name => name.Name);
    }

    public IEnumerable<string> NamesInTypeBody(string typeName)
    {
        var types = TypeBodies.Where(type => type.Name == typeName).ToList();
        var bodies = types.Select(type => type.Body).ToHashSet();
        return types.Count == 0
            ? Names.Select(name => name.Name)
            : Names.Where(name => Enclosing(name.Block).Any(bodies.Contains)
                || types.Exists(type => name.Start >= type.Header && name.Block == BlockParents[type.Body] && name.Start < Opened(type.Body)))
                .Select(name => name.Name);
    }

    private int Opened(int block)
    {
        return BlockStarts[block];
    }

    public IEnumerable<int> Enclosing(int block)
    {
        for(var current = block; current >= 0; current = BlockParents[current])
        {
            yield return current;
        }
    }
}