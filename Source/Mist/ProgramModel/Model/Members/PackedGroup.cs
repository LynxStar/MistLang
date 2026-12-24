using Storm.Runtime;

namespace Mist.ProgramModel.Model.Members;

/// <summary>
/// Fields of one type that share one whole number. <see cref="Storage"/> is the one field that holds them all, in
/// the type's field list and reached by no name in source. Each packed field is a <see cref="Property"/> whose
/// <see cref="Property.Packed"/> is its entry: read and written like stored state, with no storage of its own.
/// </summary>
internal sealed class PackedGroup(Field storage, SyntaxNode? node = null, SyntaxNode? storageNode = null)
{
    public Field Storage { get; } = storage;

    public SyntaxNode? Node { get; } = node;

    public SyntaxNode? StorageNode { get; } = storageNode;

    public List<PackedEntry> Entries { get; } = [];

    public PackedEntry Add(Property field, int? width = null, SyntaxNode? node = null)
    {
        var entry = new PackedEntry(this, field, width, 0, node);
        field.Packed = entry;
        Entries.Add(entry);
        return entry;
    }

    public PackedEntry Reserve(int bits, SyntaxNode? node = null)
    {
        var entry = new PackedEntry(this, null, null, bits, node);
        Entries.Add(entry);
        return entry;
    }
}

internal sealed class PackedEntry(PackedGroup group, Property? field, int? width, int reserved, SyntaxNode? node)
{
    public PackedGroup Group { get; } = group;

    public Property? Field { get; } = field;

    public int? Width { get; } = width;

    public int Reserved { get; } = reserved;

    public List<string> Refused { get; } = [];

    public SyntaxNode? Node { get; } = node;
}