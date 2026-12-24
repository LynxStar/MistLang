using Storm.Runtime;

namespace Mist.ProgramModel.Model.Members;

/// <summary>
/// Exploration (MIST-4210): fields of one struct that share one number. Each field is a <see cref="Property"/>
/// with no storage of its own, so every rule about properties applies to it; <see cref="Storage"/> is the
/// one ordinary field that holds them all.
/// </summary>
internal sealed class PackedGroup(Field storage, string? name, SyntaxNode node)
{
    public Field Storage { get; } = storage;

    public string? Name { get; } = name;

    public SyntaxNode Node { get; } = node;

    public List<PackedEntry> Entries { get; } = [];
}

internal sealed class PackedEntry(PackedGroup group, int? width, int? position, int gap, SyntaxNode node)
{
    public PackedGroup Group { get; } = group;

    public Property? Property { get; internal set; }

    public int? Width { get; } = width;

    public int? Position { get; } = position;

    public int Gap { get; } = gap;

    public SyntaxNode Node { get; } = node;
}
